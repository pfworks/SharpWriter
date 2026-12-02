using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using SharpWriter.Model;

namespace SharpWriter;

// OpenDocument Text (Phase 56): a .odt as LibreOffice writes one. The package
// (mimetype first, stored; the manifest; content.xml, styles.xml, meta.xml;
// pictures in Pictures/); the named styles in styles.xml with the page's
// layout and its master pages (headers and footers); each paragraph's and
// run's formatting as automatic styles in content.xml; lists as nested
// text:list, tables as table:table (tables in cells too), notes, links,
// comments, captions' numbers, index marks and date fields as ODF's own. What
// ODF has no form for that #Writer can read back (an equation's LaTeX, a date
// field's picture) goes in attributes of #Writer's own namespace, which other
// programs ignore. Tracked changes are written as they stand, accepted.
public static partial class ExportHelper
{
    /// <summary>Writes a document as OpenDocument Text.</summary>
    public static void ExportToOdt(TextDocument document, string outputPath, string documentName = "Document")
    {
        using var file = File.Create(outputPath);
        new OdtWriter(Revisions.Resolved(document, keepComments: true), documentName).Write(file);
    }

    /// <summary>The namespaces ODF uses, and #Writer's own for what only #Writer reads.</summary>
    internal static class Odf
    {
        public static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        public static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
        public static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
        public static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
        public static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
        public static readonly XNamespace Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
        public static readonly XNamespace XLink = "http://www.w3.org/1999/xlink";
        public static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
        public static readonly XNamespace Meta = "urn:oasis:names:tc:opendocument:xmlns:meta:1.0";
        public static readonly XNamespace Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
        public static readonly XNamespace Manifest = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
        public static readonly XNamespace Sw = "urn:sharpwriter:odt:1";
        public const string MimeType = "application/vnd.oasis.opendocument.text";

        public static XAttribute[] Declarations() => new[]
        {
            new XAttribute(XNamespace.Xmlns + "office", Office), new XAttribute(XNamespace.Xmlns + "style", Style),
            new XAttribute(XNamespace.Xmlns + "text", Text), new XAttribute(XNamespace.Xmlns + "table", Table),
            new XAttribute(XNamespace.Xmlns + "draw", Draw), new XAttribute(XNamespace.Xmlns + "fo", Fo),
            new XAttribute(XNamespace.Xmlns + "xlink", XLink), new XAttribute(XNamespace.Xmlns + "dc", Dc),
            new XAttribute(XNamespace.Xmlns + "meta", Meta), new XAttribute(XNamespace.Xmlns + "svg", Svg),
            new XAttribute(XNamespace.Xmlns + "sw", Sw), new XAttribute(XNamespace.Xmlns + "number", OdfDates.Namespace), new XAttribute(Office + "version", "1.3"),
        };

        /// <summary>A length as ODF writes it, in points.</summary>
        public static string Pt(double points) => Math.Round(points, 3).ToString("0.###", CultureInfo.InvariantCulture) + "pt";

        /// <summary>A style's name made one ODF allows, as LibreOffice makes them: "Heading 1" is Heading_20_1.</summary>
        public static string Name(string display) =>
            string.Concat(display.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' ? c.ToString() : $"_{(int)c:x}_"));

        /// <summary>A colour as ODF writes it: #rrggbb.</summary>
        public static string? Colour(string? hex) => hex is { Length: 7 } && hex[0] == '#' ? hex.ToLowerInvariant() : null;
    }

    private sealed class OdtWriter
    {
        private static readonly XNamespace Office = Odf.Office, Style = Odf.Style, Text = Odf.Text, Table = Odf.Table, Draw = Odf.Draw,
                                           Fo = Odf.Fo, XLink = Odf.XLink, Dc = Odf.Dc, Meta = Odf.Meta, Svg = Odf.Svg, Sw = Odf.Sw;

        private readonly TextDocument _document;
        private readonly string _name;
        private readonly IReadOnlyList<SectionRegion> _sections;
        private readonly HashSet<string> _fonts = new(StringComparer.Ordinal);
        private Dictionary<string, string> _automatic = new(StringComparer.Ordinal);   // a style's properties, as XML, to its name
        private List<XElement> _automaticStyles = new();
        private readonly Dictionary<string, string> _listStyles = new(StringComparer.Ordinal);
        private readonly List<(string Path, byte[] Data, string Mime)> _pictures = new();
        private readonly List<XElement> _dataStyles = new();
        private readonly IReadOnlyDictionary<Paragraph, IReadOnlyDictionary<int, string>> _sequenceNumbers;
        private int _footnotes, _endnotes;

        public OdtWriter(TextDocument document, string name)
        {
            _document = document;
            _name = name;
            _sections = document.Sections();
            _sequenceNumbers = Captions.Numbers(document.Paragraphs);
        }

        public void Write(Stream output)
        {
            var content = Content();
            var styles = Styles();
            var meta = MetaPart();
            using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
            // The mimetype first and stored, as ODF requires, so the file is known by its first bytes.
            var mimetype = zip.CreateEntry("mimetype", CompressionLevel.NoCompression);
            using (var stream = mimetype.Open()) stream.Write(Encoding.ASCII.GetBytes(Odf.MimeType));
            void Part(string path, XDocument xml)
            {
                using var stream = zip.CreateEntry(path, CompressionLevel.Optimal).Open();
                xml.Save(stream, SaveOptions.DisableFormatting);
            }
            Part("content.xml", content);
            Part("styles.xml", styles);
            Part("meta.xml", meta);
            foreach (var (path, data, _) in _pictures)
            {
                using var stream = zip.CreateEntry(path, CompressionLevel.NoCompression).Open();
                stream.Write(data);
            }
            Part("META-INF/manifest.xml", ManifestPart());
        }

        private XDocument ManifestPart()
        {
            XNamespace m = Odf.Manifest;
            XElement Entry(string path, string type) => new(m + "file-entry", new XAttribute(m + "full-path", path), new XAttribute(m + "media-type", type));
            return new XDocument(new XElement(m + "manifest", new XAttribute(XNamespace.Xmlns + "manifest", m), new XAttribute(m + "version", "1.3"),
                new XElement(m + "file-entry", new XAttribute(m + "full-path", "/"), new XAttribute(m + "version", "1.3"), new XAttribute(m + "media-type", Odf.MimeType)),
                Entry("content.xml", "text/xml"), Entry("styles.xml", "text/xml"), Entry("meta.xml", "text/xml"),
                _pictures.Select(p => Entry(p.Path, p.Mime))));
        }

        // ---- meta ---------------------------------------------------------

        private XDocument MetaPart()
        {
            var p = _document.Properties;
            static string When(DateTime d) => d.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
            var meta = new XElement(Office + "meta", new XElement(Meta + "generator", "#Writer"));
            if (p.Title.Length > 0) meta.Add(new XElement(Dc + "title", p.Title));
            if (p.Subject.Length > 0) meta.Add(new XElement(Dc + "subject", p.Subject));
            if (p.Description.Length > 0) meta.Add(new XElement(Dc + "description", p.Description));
            if (p.Author.Length > 0) meta.Add(new XElement(Meta + "initial-creator", p.Author));
            if (p.LastModifiedBy.Length > 0) meta.Add(new XElement(Dc + "creator", p.LastModifiedBy));
            foreach (var keyword in p.Keywords.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                meta.Add(new XElement(Meta + "keyword", keyword));
            if (p.Created is { } created) meta.Add(new XElement(Meta + "creation-date", When(created)));
            if (p.Modified is { } modified) meta.Add(new XElement(Dc + "date", When(modified)));
            return new XDocument(new XElement(Office + "document-meta", Odf.Declarations(), meta));
        }

        // ---- properties ---------------------------------------------------

        private XElement TextProperties(CharacterFormat f, bool? hyphenate = null)
        {
            _fonts.Add(f.FontFamily);
            var p = new XElement(Style + "text-properties",
                new XAttribute(Style + "font-name", f.FontFamily),
                new XAttribute(Fo + "font-size", Odf.Pt(f.FontSize)),
                new XAttribute(Fo + "font-weight", f.Bold ? "bold" : "normal"),
                new XAttribute(Fo + "font-style", f.Italic ? "italic" : "normal"));
            if (f.Underline)
            {
                p.Add(new XAttribute(Style + "text-underline-style", f.UnderlineStyle switch
                {
                    UnderlineStyle.Dotted => "dotted",
                    UnderlineStyle.Dashed => "dash",
                    UnderlineStyle.Wavy => "wave",
                    _ => "solid",
                }));
                p.Add(new XAttribute(Style + "text-underline-width", f.UnderlineStyle == UnderlineStyle.Thick ? "bold" : "auto"));
                p.Add(new XAttribute(Style + "text-underline-color", Odf.Colour(f.UnderlineColour) ?? "font-color"));
                if (f.UnderlineStyle == UnderlineStyle.Double) p.Add(new XAttribute(Style + "text-underline-type", "double"));
                if (f.UnderlineStyle == UnderlineStyle.Words) p.Add(new XAttribute(Style + "text-underline-mode", "skip-white-space"));
            }
            else p.Add(new XAttribute(Style + "text-underline-style", "none"));
            p.Add(new XAttribute(Style + "text-line-through-style", f.Strikethrough ? "solid" : "none"));
            if (Odf.Colour(f.Foreground) is { } colour) p.Add(new XAttribute(Fo + "color", colour));
            if (Odf.Colour(f.Highlight) is { } highlight) p.Add(new XAttribute(Fo + "background-color", highlight));
            if (f.Position != VerticalPosition.Normal) p.Add(new XAttribute(Style + "text-position", f.Position == VerticalPosition.Superscript ? "super 58%" : "sub 58%"));
            if (f.SmallCaps) p.Add(new XAttribute(Fo + "font-variant", "small-caps"));
            if (f.AllCaps) p.Add(new XAttribute(Fo + "text-transform", "uppercase"));
            if (f.Hidden) p.Add(new XAttribute(Text + "display", "none"));
            if (hyphenate is { } h)
            {
                p.Add(new XAttribute(Fo + "hyphenate", h ? "true" : "false"));
                if (h) p.Add(new XAttribute(Fo + "hyphenation-remain-char-count", Hyphenator.LeftMin), new XAttribute(Fo + "hyphenation-push-char-count", Hyphenator.RightMin));
            }
            return p;
        }

        private XElement ParagraphProperties(ParagraphFormat f, bool withBreak = true)
        {
            var p = new XElement(Style + "paragraph-properties",
                new XAttribute(Fo + "text-align", f.Alignment switch
                {
                    ParagraphAlignment.Center => "center",
                    ParagraphAlignment.Right => "end",
                    ParagraphAlignment.Justify => "justify",
                    _ => "start",
                }),
                new XAttribute(Fo + "margin-right", Odf.Pt(f.IndentRight)),
                new XAttribute(Fo + "margin-top", Odf.Pt(f.SpaceBefore)),
                new XAttribute(Fo + "margin-bottom", Odf.Pt(f.SpaceAfter)));
            // A list item's indents are its level's, as Word's are, unless it has its own.
            if (!f.IsList || f.IndentLeft != 0 || f.FirstLineIndent != 0)
                p.Add(new XAttribute(Fo + "margin-left", Odf.Pt(f.IndentLeft)), new XAttribute(Fo + "text-indent", Odf.Pt(f.FirstLineIndent)));
            switch (f.LineRule)
            {
                case LineSpacingRule.Exactly when f.LinePoints > 0: p.Add(new XAttribute(Fo + "line-height", Odf.Pt(f.LinePoints))); break;
                case LineSpacingRule.AtLeast when f.LinePoints > 0: p.Add(new XAttribute(Style + "line-height-at-least", Odf.Pt(f.LinePoints))); break;
                default: p.Add(new XAttribute(Fo + "line-height", Math.Round(f.LineSpacing * 100).ToString(CultureInfo.InvariantCulture) + "%")); break;
            }
            if (f.KeepWithNext) p.Add(new XAttribute(Fo + "keep-with-next", "always"));
            if (f.KeepTogether) p.Add(new XAttribute(Fo + "keep-together", "always"));
            p.Add(new XAttribute(Fo + "widows", f.WidowControl ? "2" : "0"), new XAttribute(Fo + "orphans", f.WidowControl ? "2" : "0"));
            if (withBreak && f.BreakBefore != BreakKind.None) p.Add(new XAttribute(Fo + "break-before", f.BreakBefore == BreakKind.Column ? "column" : "page"));
            if (f.SuppressLineNumbers) p.Add(new XAttribute(Text + "number-lines", "false"));
            if (f.Box is { } box)
            {
                var rule = box.HasBorder ? $"{Odf.Pt(box.BorderWidth)} {(box.Style == BorderStyle.Double ? "double" : box.Style == BorderStyle.Dotted ? "dotted" : box.Style == BorderStyle.Dashed ? "dashed" : "solid")} {Odf.Colour(box.Border) ?? "#000000"}" : "none";
                p.Add(new XAttribute(Fo + "border-top", box.Has(BoxEdges.Top) ? rule : "none"), new XAttribute(Fo + "border-bottom", box.Has(BoxEdges.Bottom) ? rule : "none"),
                      new XAttribute(Fo + "border-left", box.Has(BoxEdges.Left) ? rule : "none"), new XAttribute(Fo + "border-right", box.Has(BoxEdges.Right) ? rule : "none"),
                      new XAttribute(Fo + "padding", Odf.Pt(ParagraphBox.Padding)));
                if (Odf.Colour(box.Fill) is { } fill) p.Add(new XAttribute(Fo + "background-color", fill));
            }
            if (f.Tabs is { Count: > 0 } tabs)
                p.Add(new XElement(Style + "tab-stops", tabs.Select(t =>
                {
                    var stop = new XElement(Style + "tab-stop", new XAttribute(Style + "position", Odf.Pt(t.Position)));
                    if (t.Alignment != TabAlignment.Left)
                        stop.Add(new XAttribute(Style + "type", t.Alignment switch { TabAlignment.Center => "center", TabAlignment.Right => "right", _ => "char" }));
                    if (t.Alignment == TabAlignment.Decimal) stop.Add(new XAttribute(Style + "char", "."));
                    if (t.Leader != TabLeader.None)
                        stop.Add(new XAttribute(Style + "leader-style", t.Leader == TabLeader.Dots ? "dotted" : t.Leader == TabLeader.Dashes ? "dash" : "solid"),
                                 new XAttribute(Style + "leader-text", t.Leader == TabLeader.Dots ? "." : t.Leader == TabLeader.Dashes ? "-" : "_"));
                    return stop;
                })));
            if (f.DropCap is { } drop)
                p.Add(new XElement(Style + "drop-cap", new XAttribute(Style + "lines", drop.Lines), new XAttribute(Style + "length", 1),
                                   new XAttribute(Style + "distance", Odf.Pt(drop.Distance))));
            return p;
        }

        /// <summary>An automatic style for these properties: the one already made for the same, else a new one.</summary>
        private string Automatic(string family, string prefix, string? parent, params XElement?[] properties)
        {
            var element = new XElement(Style + "style", new XAttribute(Style + "family", family));
            if (parent != null) element.Add(new XAttribute(Style + "parent-style-name", parent));
            foreach (var property in properties) if (property != null) element.Add(property);
            var key = element.ToString(SaveOptions.DisableFormatting);
            if (_automatic.TryGetValue(key, out var name)) return name;
            name = prefix + (_automatic.Count(k => k.Value.StartsWith(prefix, StringComparison.Ordinal) && char.IsDigit(k.Value[prefix.Length..].FirstOrDefault('x'))) + 1);
            element.SetAttributeValue(Style + "name", name);
            _automatic[key] = name;
            _automaticStyles.Add(element);
            return name;
        }

        /// <summary>A paragraph style's name: Normal is ODF's Standard; the rest as the style sheet names them.</summary>
        private static string StyleName(string? name) => string.IsNullOrEmpty(name) || name == StyleSheet.NormalStyle ? "Standard" : Odf.Name(name);

        private string ParagraphStyleFor(Paragraph paragraph, string? masterPage)
        {
            var f = paragraph.Format;
            var hyphenate = _document.Hyphenation.Automatic && !f.NoHyphenation ? (bool?)null : f.NoHyphenation ? false : null;
            var properties = ParagraphProperties(f, withBreak: masterPage == null);
            var element = new XElement(Style + "style", new XAttribute(Style + "family", "paragraph"));
            return Automatic("paragraph", "P", StyleName(f.StyleName), properties,
                hyphenate == false ? new XElement(Style + "text-properties", new XAttribute(Fo + "hyphenate", "false")) : null)
                is var name && masterPage != null ? WithMaster(name, masterPage) : name;
        }

        /// <summary>A paragraph style that also starts a new page in a section's own master page.</summary>
        private string WithMaster(string automatic, string masterPage)
        {
            var source = _automaticStyles.First(s => (string?)s.Attribute(Style + "name") == automatic);
            var copy = new XElement(source);
            copy.Attribute(Style + "name")!.Remove();
            copy.Add(new XAttribute(Style + "master-page-name", masterPage));
            var key = copy.ToString(SaveOptions.DisableFormatting);
            if (_automatic.TryGetValue(key, out var name)) return name;
            name = "PM" + (_automatic.Count + 1);
            copy.SetAttributeValue(Style + "name", name);
            _automatic[key] = name;
            _automaticStyles.Add(copy);
            return name;
        }

        private string TextStyleFor(CharacterFormat f) => Automatic("text", "T", null, TextProperties(f));

        // ---- the body -----------------------------------------------------

        private XDocument Content()
        {
            var body = new XElement(Office + "text");
            var paragraphs = _document.Paragraphs;
            var sectionStarts = _sections.Skip(1).ToDictionary(s => s.FirstParagraph, s => "MP" + s.Index);
            WriteBlock(body, Enumerable.Range(0, paragraphs.Count).ToList(), 0, sectionStarts);
            var fonts = new XElement(Office + "font-face-decls", _fonts.OrderBy(f => f).Select(f =>
                new XElement(Style + "font-face", new XAttribute(Style + "name", f), new XAttribute(Svg + "font-family", f))));
            return new XDocument(new XElement(Office + "document-content", Odf.Declarations(),
                fonts,
                new XElement(Office + "automatic-styles", _dataStyles, _automaticStyles, _listStyles.Values.Select(n => ListStyle(n))),
                new XElement(Office + "body", body)));
        }

        /// <summary>
        /// The paragraphs at a table depth, in order: each a paragraph or a heading,
        /// a run of list items a nested text:list, and the paragraphs of a table one
        /// level deeper a table:table, its cells written the same way a level down.
        /// </summary>
        private void WriteBlock(XElement into, IReadOnlyList<int> indices, int depth, IReadOnlyDictionary<int, string>? sectionStarts)
        {
            var paragraphs = _document.Paragraphs;
            var lists = new ListWriter(this, into);
            for (var k = 0; k < indices.Count;)
            {
                var index = indices[k];
                var paragraph = paragraphs[index];
                var levels = paragraph.Format.TableLevels();
                if (levels.Count > depth)
                {
                    // A table at this depth: every paragraph from here in the same one.
                    lists.Close();
                    var table = levels[depth].Table;
                    var run = new List<int>();
                    while (k < indices.Count && paragraphs[indices[k]].Format.TableLevels() is var l && l.Count > depth && l[depth].Table.Id == table.Id)
                        run.Add(indices[k++]);
                    into.Add(TableElement(table, run, depth));
                    continue;
                }
                string? master = sectionStarts != null && sectionStarts.TryGetValue(index, out var m) ? m : null;
                foreach (var element in ParagraphElements(index, master, out var listed))
                {
                    if (listed && paragraph.Format.IsList) lists.Add(paragraph, element);
                    else
                    {
                        lists.Close();
                        into.Add(element);
                    }
                }
                k++;
            }
            lists.Close();
        }

        /// <summary>Lists as ODF nests them: an item at a deeper level in a text:list inside the item before it.</summary>
        private sealed class ListWriter
        {
            private readonly OdtWriter _writer;
            private readonly XElement _into;
            private readonly Stack<XElement> _open = new();   // the open text:list-items, outermost at the bottom
            private string? _style;

            public ListWriter(OdtWriter writer, XElement into) => (_writer, _into) = (writer, into);

            public void Add(Paragraph paragraph, XElement element)
            {
                var style = _writer.ListStyleFor(paragraph);
                var level = Math.Clamp(paragraph.Format.ListLevel, 0, 9);
                if (_style != style) Close();
                if (_open.Count == 0)
                {
                    var list = new XElement(Text + "list", new XAttribute(Text + "style-name", style));
                    _into.Add(list);
                    var item = new XElement(Text + "list-item");
                    list.Add(item);
                    _open.Push(item);
                    _style = style;
                }
                else
                {
                    while (_open.Count > level + 1) _open.Pop();
                    if (_open.Count == level + 1)
                    {
                        var current = _open.Pop();
                        var item = new XElement(Text + "list-item");
                        current.Parent!.Add(item);
                        _open.Push(item);
                    }
                }
                while (_open.Count < level + 1)
                {
                    var inner = new XElement(Text + "list");
                    _open.Peek().Add(inner);
                    var item = new XElement(Text + "list-item");
                    inner.Add(item);
                    _open.Push(item);
                }
                _open.Peek().Add(element);
            }

            public void Close()
            {
                _open.Clear();
                _style = null;
            }
        }

        /// <summary>A paragraph's list style: one for each list definition the document uses.</summary>
        private string ListStyleFor(Paragraph paragraph)
        {
            var f = paragraph.Format;
            var definition = _document.Styles.List(f.ListId) ?? (f.List == ListKind.Bullet ? ListLibrary.DefaultBullets : ListLibrary.DefaultNumbers);
            var key = (f.ListId ?? f.List.ToString());
            if (_listStyles.TryGetValue(key, out var name)) return name;
            name = "L" + (_listStyles.Count + 1);
            _listStyles[key] = name;
            _listDefinitions[name] = definition;
            return name;
        }

        private readonly Dictionary<string, ListDefinition> _listDefinitions = new(StringComparer.Ordinal);

        private XElement ListStyle(string name)
        {
            var definition = _listDefinitions[name];
            var style = new XElement(Text + "list-style", new XAttribute(Style + "name", name));
            for (var level = 0; level < 10; level++)
            {
                var format = definition.Level(level);
                var position = new XElement(Style + "list-level-properties",
                    new XAttribute(Text + "list-level-position-and-space-mode", "label-alignment"),
                    new XElement(Style + "list-level-label-alignment",
                        new XAttribute(Text + "label-followed-by", "listtab"),
                        new XAttribute(Text + "list-tab-stop-position", Odf.Pt(format.TextAt)),
                        new XAttribute(Fo + "text-indent", Odf.Pt(format.NumberAt - format.TextAt)),
                        new XAttribute(Fo + "margin-left", Odf.Pt(format.TextAt))));
                if (format.IsBullet)
                {
                    var bullet = new XElement(Text + "list-level-style-bullet", new XAttribute(Text + "level", level + 1),
                        new XAttribute(Text + "bullet-char", format.Pattern.Length > 0 ? format.Pattern[..1] : "•"), position);
                    if (format.Font != null) bullet.Add(new XElement(Style + "text-properties", new XAttribute(Fo + "font-family", format.Font)));
                    style.Add(bullet);
                    continue;
                }
                // ODF's number: a prefix, the number in its form, a suffix; and how many levels above it show.
                var pattern = format.Pattern;
                var own = pattern.IndexOf("%" + (level + 1), StringComparison.Ordinal);
                var first = pattern.IndexOf('%');
                var prefix = first > 0 ? pattern[..first] : "";
                var suffix = own >= 0 ? pattern[(own + 2)..] : "";
                var shown = Enumerable.Range(1, level + 1).Count(l => pattern.Contains("%" + l, StringComparison.Ordinal));
                var number = new XElement(Text + "list-level-style-number", new XAttribute(Text + "level", level + 1),
                    new XAttribute(Style + "num-format", format.Style switch
                    {
                        ListNumberStyle.LowerLetter => "a",
                        ListNumberStyle.UpperLetter => "A",
                        ListNumberStyle.LowerRoman => "i",
                        ListNumberStyle.UpperRoman => "I",
                        ListNumberStyle.None => "",
                        _ => "1",
                    }));
                if (prefix.Length > 0) number.Add(new XAttribute(Style + "num-prefix", prefix));
                if (suffix.Length > 0) number.Add(new XAttribute(Style + "num-suffix", suffix));
                if (shown > 1) number.Add(new XAttribute(Text + "display-levels", shown));
                if (format.Start != 1) number.Add(new XAttribute(Text + "start-value", format.Start));
                number.Add(position);
                style.Add(number);
            }
            return style;
        }

        /// <summary>
        /// A paragraph's elements: itself (a heading with its outline level, or a
        /// paragraph); or for a table of contents, a stat block or an index, the
        /// lines they show, each a paragraph.
        /// </summary>
        private IEnumerable<XElement> ParagraphElements(int index, string? master, out bool listed)
        {
            var paragraph = _document.Paragraphs[index];
            listed = true;
            var shown = ShownLines(paragraph);
            if (shown != null)
            {
                listed = false;
                var styleName = ParagraphStyleFor(paragraph.WithFormat(paragraph.Format with { List = ListKind.None }), master);
                return shown.Select(line => new XElement(Text + "p", new XAttribute(Text + "style-name", styleName), Inline(new Paragraph(line), -1)));
            }
            var outline = paragraph.Format.InTable ? 0 : DocumentOutline.LevelOf(_document, paragraph);
            var element = outline > 0
                ? new XElement(Text + "h", new XAttribute(Text + "outline-level", outline))
                : new XElement(Text + "p");
            element.Add(new XAttribute(Text + "style-name", ParagraphStyleFor(paragraph, master)));
            element.Add(Inline(paragraph, index));
            return new[] { element };
        }

        /// <summary>What an object a paragraph holds alone shows, line by line; null for an ordinary paragraph.</summary>
        private IReadOnlyList<string>? ShownLines(Paragraph paragraph)
        {
            foreach (var run in paragraph.Runs)
            {
                if (run.Toc is { } toc)
                    return new[] { toc.Title }.Concat(DocumentOutline.Of(_document).Where(e => e.Level <= toc.Levels).Select(e => new string('\t', e.Level - 1) + e.Text)).ToList();
                if (run.StatBlock is { } block) return block.PlainText().Split('\n');
                if (run.IsBibliography) return Citations.Entries(_document).Select(Citations.Plain).ToList();
                if (run.Index is { } index) return Indexing.Plain(_document.Paragraphs, index).Select(e => new string('\t', e.Level) + e.Text).ToList();
            }
            return null;
        }

        /// <summary>A paragraph's runs: spans for their lettering, links, comments, notes, pictures, fields.</summary>
        private IEnumerable<XNode> Inline(Paragraph paragraph, int index)
        {
            var nodes = new List<XNode>();
            var baseline = _document.Styles.Contains(paragraph.Format.StyleName) ? _document.Styles.Get(paragraph.Format.StyleName).Character : null;
            XElement? link = null;
            var open = new List<int>();
            var at = 0;
            foreach (var run in paragraph.Runs)
            {
                var f = run.Format;
                // Comments: an annotation where one starts, its end where it stops.
                var ids = (f.Comments ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(s => int.TryParse(s, out var id) ? id : -1).Where(i => i >= 0).ToList();
                foreach (var ended in open.Except(ids).ToList())
                {
                    nodes.Add(new XElement(Office + "annotation-end", new XAttribute(Office + "name", "c" + ended)));
                    open.Remove(ended);
                }
                foreach (var started in ids.Except(open).ToList())
                {
                    foreach (var comment in _document.Comments.Where(c => c.Id == started || c.ParentId == started))
                        nodes.Add(Annotation(comment, comment.Id == started ? "c" + started : null));
                    open.Add(started);
                }

                var target = link;
                if (f.Link != (string?)link?.Attribute(XLink + "href"))
                {
                    link = f.Link == null ? null : new XElement(Text + "a", new XAttribute(XLink + "type", "simple"), new XAttribute(XLink + "href", f.Link));
                    if (link != null) nodes.Add(link);
                }
                void Put(XNode node) { if (link != null) link.Add(node); else nodes.Add(node); }

                foreach (var node in RunNodes(paragraph, index, run, at, baseline)) Put(node);
                at += run.Length;
            }
            foreach (var ended in open) nodes.Add(new XElement(Office + "annotation-end", new XAttribute(Office + "name", "c" + ended)));
            return nodes;
        }

        private XElement Annotation(Comment comment, string? name)
        {
            var annotation = new XElement(Office + "annotation");
            if (name != null) annotation.Add(new XAttribute(Office + "name", name));
            if (comment.Author.Length > 0) annotation.Add(new XElement(Dc + "creator", comment.Author));
            annotation.Add(new XElement(Dc + "date", comment.Date.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)));
            foreach (var line in comment.Text.Split('\n')) annotation.Add(new XElement(Text + "p", line));
            return annotation;
        }

        private IEnumerable<XNode> RunNodes(Paragraph paragraph, int index, Run run, int at, CharacterFormat? baseline)
        {
            var f = run.Format with { Comments = null, Link = null, Revision = null, Bookmarks = null };
            XElement Span(params object[] content) =>
                baseline != null && f == (baseline with { Comments = null, Link = null, Revision = null, Bookmarks = null })
                    ? new XElement(Text + "span", content)
                    : new XElement(Text + "span", new XAttribute(Text + "style-name", TextStyleFor(f)), content);

            if (run.Image is { } image)
            {
                yield return Frame(image, null);
                yield break;
            }
            if (run.Equation is { } equation)
            {
                var picture = EquationAsPicture(run);
                if (picture.Image is { } drawn)
                {
                    var frame = Frame(drawn, equation.Latex);
                    frame.Add(new XAttribute(Sw + "latex", equation.Latex), new XAttribute(Sw + "display", equation.Display ? "true" : "false"));
                    yield return frame;
                }
                else yield return Span(picture.Text);
                yield break;
            }
            if (run.Note is { } note)
            {
                var number = note.Kind == NoteKind.Endnote ? ++_endnotes : ++_footnotes;
                yield return new XElement(Text + "note", new XAttribute(Text + "id", (note.Kind == NoteKind.Endnote ? "edn" : "ftn") + number),
                    new XAttribute(Text + "note-class", note.Kind == NoteKind.Endnote ? "endnote" : "footnote"),
                    new XElement(Text + "note-citation", number),
                    new XElement(Text + "note-body", note.Paragraphs.Select(p => new XElement(Text + "p",
                        new XAttribute(Text + "style-name", Automatic("paragraph", "P", note.Kind == NoteKind.Endnote ? "Endnote" : "Footnote", ParagraphProperties(p.Format))),
                        Inline(p, -1)))));
                yield break;
            }
            if (run.Citation is { } citation)
            {
                yield return Span(Citations.Shown(_document, citation));
                yield break;
            }
            if (run.CrossRef is { } reference)
            {
                yield return Span(CrossReferences.Shown(_document, Math.Max(0, index), reference, _ => null));
                yield break;
            }
            if (run.Sequence is { } sequence)
            {
                var shown = index >= 0 && _sequenceNumbers.TryGetValue(paragraph, out var own) && own.TryGetValue(at, out var s) ? s : "1";
                yield return Span(new XElement(Text + "sequence", new XAttribute(Text + "name", Captions.FieldLabel(sequence.Label)),
                    new XAttribute(Style + "num-format", sequence.Format switch
                    {
                        PageNumberFormat.LowerRoman => "i", PageNumberFormat.UpperRoman => "I",
                        PageNumberFormat.LowerLetter => "a", PageNumberFormat.UpperLetter => "A", _ => "1",
                    }), new XAttribute(Sw + "label", sequence.Label), shown));
                yield break;
            }
            if (run.IndexMark is { } mark)
            {
                var levels = mark.Entry.Split(':');
                var element = new XElement(Text + "alphabetical-index-mark", new XAttribute(Text + "string-value", levels[^1]));
                if (levels.Length > 1) element.Add(new XAttribute(Text + "key1", levels[0]));
                if (levels.Length > 2) element.Add(new XAttribute(Text + "key2", levels[1]));
                if (mark.See != null) element.Add(new XAttribute(Sw + "see", mark.See));
                yield return element;
                yield break;
            }
            // A table formula (Phase 61.3): its result as text; ODF's own formulas are not Word's.
            if (run.DateField is { Kind: DateFieldKind.Formula } formula)
            {
                yield return Span(TextNodes(formula.Result).ToArray());
                yield break;
            }
            if (run.DateField is { } date)
            {
                var name = date.Kind switch
                {
                    DateFieldKind.Time => "time",
                    DateFieldKind.CreateDate => "creation-date",
                    DateFieldKind.SaveDate => "modification-date",
                    _ => "date",
                };
                var field = new XElement(Text + name, DateFields.Shown(date, _document.Properties));
                // Its form as ODF's data style, as Word writes one; and the picture itself, for #Writer.
                var dataStyle = "N" + (_dataStyles.Count + 1);
                _dataStyles.Add(OdfDates.Style(dataStyle, date.Effective));
                field.Add(new XAttribute(Style + "data-style-name", dataStyle));
                if (date.Picture.Length > 0) field.Add(new XAttribute(Sw + "picture", date.Picture));
                yield return Span(field);
                yield break;
            }
            if (run.IsObject) yield break;
            yield return Span(TextNodes(run.Text).ToArray());
        }

        /// <summary>Text as ODF keeps it: tabs, line breaks and runs of spaces as their elements.</summary>
        private static IEnumerable<object> TextNodes(string text)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (c is '\t' or TextDocument.LineBreak || (c == ' ' && (i == 0 || text[i - 1] == ' ' || i == text.Length - 1)))
                {
                    if (sb.Length > 0) { yield return sb.ToString(); sb.Clear(); }
                    if (c == '\t') yield return new XElement(Text + "tab");
                    else if (c == TextDocument.LineBreak) yield return new XElement(Text + "line-break");
                    else
                    {
                        var count = 1;
                        while (i + 1 < text.Length && text[i + 1] == ' ') { count++; i++; }
                        var s = new XElement(Text + "s");
                        if (count > 1) s.Add(new XAttribute(Text + "c", count));
                        yield return s;
                    }
                    continue;
                }
                sb.Append(c);
            }
            if (sb.Length > 0) yield return sb.ToString();
        }

        /// <summary>A picture's frame: in the line, or floated to a side with the text wrapping round it.</summary>
        private XElement Frame(ImageContent image, string? title)
        {
            var extension = image.Format switch { "jpeg" or "jpg" => "jpg", "gif" => "gif", "bmp" => "bmp", _ => "png" };
            var path = $"Pictures/{_pictures.Count + 1}.{extension}";
            _pictures.Add((path, image.ToBytes(), extension switch { "jpg" => "image/jpeg", "gif" => "image/gif", "bmp" => "image/bmp", _ => "image/png" }));
            var floated = image.Wrap != ImageWrap.None;
            var graphic = Automatic("graphic", "fr", null, new XElement(Style + "graphic-properties",
                floated
                    ? new object[]
                    {
                        new XAttribute(Style + "wrap", image.Wrap == ImageWrap.Left ? "right" : "left"),
                        new XAttribute(Style + "horizontal-pos", image.Wrap == ImageWrap.Left ? "left" : "right"),
                        new XAttribute(Style + "horizontal-rel", "paragraph"),
                        new XAttribute(Style + "vertical-pos", "top"), new XAttribute(Style + "vertical-rel", "paragraph"),
                        new XAttribute(Fo + "margin-left", Odf.Pt(6)), new XAttribute(Fo + "margin-right", Odf.Pt(6)),
                    }
                    : new object[] { new XAttribute(Style + "vertical-pos", "bottom"), new XAttribute(Style + "vertical-rel", "baseline") }));
            var frame = new XElement(Draw + "frame", new XAttribute(Draw + "style-name", graphic), new XAttribute(Draw + "name", "Picture " + _pictures.Count),
                new XAttribute(Text + "anchor-type", floated ? "paragraph" : "as-char"),
                new XAttribute(Svg + "width", Odf.Pt(image.Width)), new XAttribute(Svg + "height", Odf.Pt(image.Height)),
                new XElement(Draw + "image", new XAttribute(XLink + "href", path), new XAttribute(XLink + "type", "simple"),
                    new XAttribute(XLink + "show", "embed"), new XAttribute(XLink + "actuate", "onLoad")));
            if (title != null) frame.Add(new XElement(Svg + "title", title));
            else if (image.AltText.Length > 0) frame.Add(new XElement(Svg + "desc", image.AltText));
            return frame;
        }

        /// <summary>A table: its columns' widths, its header rows, each cell (or the cells a merged one covers).</summary>
        private XElement TableElement(TableFormat format, IReadOnlyList<int> indices, int depth)
        {
            var paragraphs = _document.Paragraphs;
            var number = _automaticStyles.Count(s => (string?)s.Attribute(Style + "family") == "table") + 1;
            var width = format.ColumnWidths.Count == format.ColumnCount ? format.ColumnWidths.Sum() : 0;
            var tableStyle = Automatic("table", "Table", null, new XElement(Style + "table-properties",
                width > 0 ? new XAttribute(Style + "width", Odf.Pt(width)) : null,
                format.Fit == TableFit.Window ? new XAttribute(Style + "rel-width", "100%") : null,   // AutoFit to window (Phase 61)
                new XAttribute(Table + "align", "margins")));
            var rule = format.BorderWidth > 0 ? $"{Odf.Pt(format.BorderWidth)} solid {Odf.Colour(format.BorderColor) ?? "#000000"}" : "none";
            static string Rule(StyleBorder b) => b.Shown ? $"{Odf.Pt(b.Width)} {(b.Kind == BorderStyle.Double ? "double" : b.Kind == BorderStyle.Dotted ? "dotted" : b.Kind == BorderStyle.Dashed ? "dashed" : "solid")} {b.Colour}" : "none";
            string StyledCell(CellLook look) => Automatic("table-cell", "Cell", null, new XElement(Style + "table-cell-properties",
                new XAttribute(Fo + "border-top", Rule(look.Top)), new XAttribute(Fo + "border-left", Rule(look.Left)),
                new XAttribute(Fo + "border-bottom", Rule(look.Bottom)), new XAttribute(Fo + "border-right", Rule(look.Right)),
                new XAttribute(Fo + "padding-left", Odf.Pt(format.CellPadding)), new XAttribute(Fo + "padding-right", Odf.Pt(format.CellPadding)),
                new XAttribute(Fo + "padding-top", Odf.Pt(format.CellPaddingVertical ?? format.CellPadding)), new XAttribute(Fo + "padding-bottom", Odf.Pt(format.CellPaddingVertical ?? format.CellPadding)),
                look.Fill is { } fill ? new XAttribute(Fo + "background-color", fill) : null));
            string CellStyle(bool header) => Automatic("table-cell", "Cell", null, new XElement(Style + "table-cell-properties",
                new XAttribute(Fo + "border", rule), new XAttribute(Fo + "padding-left", Odf.Pt(format.CellPadding)), new XAttribute(Fo + "padding-right", Odf.Pt(format.CellPadding)),
                new XAttribute(Fo + "padding-top", Odf.Pt(format.CellPaddingVertical ?? format.CellPadding)), new XAttribute(Fo + "padding-bottom", Odf.Pt(format.CellPaddingVertical ?? format.CellPadding)),
                header && Odf.Colour(format.HeaderShading) is { } shade ? new XAttribute(Fo + "background-color", shade) : null));
            var table = new XElement(Table + "table", new XAttribute(Table + "name", "Table" + number), new XAttribute(Table + "style-name", tableStyle));
            for (var c = 0; c < format.ColumnCount; c++)
            {
                var column = new XElement(Table + "table-column");
                if (format.ColumnWidths.Count == format.ColumnCount)
                    column.Add(new XAttribute(Table + "style-name", Automatic("table-column", "Column", null,
                        new XElement(Style + "table-column-properties", new XAttribute(Style + "column-width", Odf.Pt(format.ColumnWidths[c]))))));
                table.Add(column);
            }

            // Each cell's paragraphs, by the cell that owns them at this depth.
            var cells = new Dictionary<(int Row, int Column), (TableCellRef Cell, List<int> Paragraphs)>();
            foreach (var i in indices)
            {
                var level = paragraphs[i].Format.TableLevels()[depth];
                var key = (level.Cell.Row, level.Cell.Column);
                if (!cells.TryGetValue(key, out var entry)) cells[key] = entry = (level.Cell, new List<int>());
                entry.Paragraphs.Add(i);
            }
            XElement? headerRows = format.HeaderRows > 0 ? new XElement(Table + "table-header-rows") : null;
            if (headerRows != null) table.Add(headerRows);
            for (var r = 0; r < format.RowCount; r++)
            {
                var row = new XElement(Table + "table-row");
                // Its height (Phase 60): exactly, as row-height, or at least, as min-row-height.
                if (format.RowHeightOf(r) is var height && Math.Abs(height) >= 0.05)
                    row.Add(new XAttribute(Table + "style-name", Automatic("table-row", "Row", null, new XElement(Style + "table-row-properties",
                        new XAttribute(Style + (height < 0 ? "row-height" : "min-row-height"), Odf.Pt(Math.Abs(height))),
                        height < 0 ? new XAttribute(Fo + "keep-together", "always") : null))));
                for (var c = 0; c < format.ColumnCount; c++)
                {
                    if (!cells.TryGetValue((r, c), out var entry))
                    {
                        row.Add(new XElement(Table + "covered-table-cell"));
                        continue;
                    }
                    // A styled table's cell (Phase 61.2): its style's rules and fill, as drawn.
                    var styled = TableStyles.Find(format.StyleName, _document.TableStyles) is { } cellStyle
                        ? StyledCell(TableStyles.LookOf(cellStyle, format.ShownLook, format.RowCount, format.ColumnCount, entry.Cell))
                        : null;
                    var cell = new XElement(Table + "table-cell", new XAttribute(Table + "style-name", styled ?? CellStyle(r < format.HeaderRows)), new XAttribute(Office + "value-type", "string"));
                    if (entry.Cell.ColumnSpan > 1) cell.Add(new XAttribute(Table + "number-columns-spanned", entry.Cell.ColumnSpan));
                    if (entry.Cell.RowSpan > 1) cell.Add(new XAttribute(Table + "number-rows-spanned", entry.Cell.RowSpan));
                    WriteBlock(cell, entry.Paragraphs, depth + 1, null);
                    if (!cell.Elements().Any()) cell.Add(new XElement(Text + "p"));
                    row.Add(cell);
                }
                (r < format.HeaderRows ? headerRows! : table).Add(row);
            }
            return table;
        }

        // ---- styles.xml: the named styles, the page, its headers and footers --

        private XDocument Styles()
        {
            var normal = _document.Styles.Get(StyleSheet.NormalStyle);
            var hyphenate = _document.Hyphenation.Automatic;
            var named = new XElement(Office + "styles",
                new XElement(Style + "default-style", new XAttribute(Style + "family", "paragraph"),
                    new XElement(Style + "paragraph-properties", new XAttribute(Style + "tab-stop-distance", Odf.Pt(TabStops.DefaultInterval))),
                    TextProperties(normal.Character, hyphenate)));
            foreach (var style in _document.Styles.Styles)
            {
                var element = new XElement(Style + "style", new XAttribute(Style + "name", StyleName(style.Name)), new XAttribute(Style + "family", "paragraph"));
                if (style.Name != StyleSheet.NormalStyle) element.Add(new XAttribute(Style + "display-name", style.Name), new XAttribute(Style + "parent-style-name", "Standard"));
                if (style.NextStyle is { Length: > 0 } next) element.Add(new XAttribute(Style + "next-style-name", StyleName(next)));
                var level = style.OutlineLevel > 0 ? style.OutlineLevel : DocumentOutline.LevelOf(_document, new Paragraph(Array.Empty<Run>(), style.Paragraph with { StyleName = style.Name }));
                if (level > 0) element.Add(new XAttribute(Style + "default-outline-level", level), new XAttribute(Style + "class", "text"));
                element.Add(ParagraphProperties(style.Paragraph, withBreak: false), TextProperties(style.Character));
                named.Add(element);
            }
            // Notes' own, for their paragraphs.
            foreach (var noteStyle in new[] { "Footnote", "Endnote" })
                if (!_document.Styles.Contains(noteStyle))
                    named.Add(new XElement(Style + "style", new XAttribute(Style + "name", noteStyle), new XAttribute(Style + "family", "paragraph"),
                        new XAttribute(Style + "parent-style-name", "Standard"), TextProperties(normal.Character with { FontSize = Math.Max(6, normal.Character.FontSize - 2) })));

            // Line numbers, the document's in ODF: the first section's that has them.
            if (_sections.Select(s => s.Format.LineNumbers).FirstOrDefault(l => l != null) is { } lines)
                named.Add(new XElement(Text + "linenumbering-configuration", new XAttribute(Text + "number-lines", "true"),
                    new XAttribute(Text + "offset", Odf.Pt(lines.EffectiveDistance)), new XAttribute(Style + "num-format", "1"),
                    new XAttribute(Text + "number-position", "left"), new XAttribute(Text + "increment", lines.CountBy),
                    new XAttribute(Text + "restart-on-page", lines.Restart == LineNumberRestart.EachPage ? "true" : "false")));
            else named.Add(new XElement(Text + "linenumbering-configuration", new XAttribute(Text + "number-lines", "false")));

            // styles.xml's automatic styles are its own: none of content.xml's may be named here.
            (_automatic, _automaticStyles) = (new Dictionary<string, string>(StringComparer.Ordinal), new List<XElement>());
            var automatic = new XElement(Office + "automatic-styles");
            var masters = new XElement(Office + "master-styles");
            foreach (var section in _sections)
            {
                var layout = "PL" + section.Index;
                automatic.Add(PageLayout(layout, section));
                masters.Add(MasterPage(section.Index == 0 ? "Standard" : "MP" + section.Index, layout, section));
            }
            automatic.Add(_automaticStyles);
            var fonts = new XElement(Office + "font-face-decls", _fonts.OrderBy(f => f).Select(f =>
                new XElement(Style + "font-face", new XAttribute(Style + "name", f), new XAttribute(Svg + "font-family", f))));
            return new XDocument(new XElement(Office + "document-styles", Odf.Declarations(), fonts, named, automatic, masters));
        }

        private XElement PageLayout(string name, SectionRegion section)
        {
            var setup = section.Setup.Sanitized();
            var hasHeader = !section.Header.IsEmpty || section.Format.OddEven || section.Format.DifferentFirst;
            var hasFooter = !section.Footer.IsEmpty || section.Format.OddEven || section.Format.DifferentFirst;
            // ODF's header stands inside the top margin: the page's margin is the header's distance, Word's half inch.
            const double furniture = PageBorder.FurnitureDistance;
            var properties = new XElement(Style + "page-layout-properties",
                new XAttribute(Fo + "page-width", Odf.Pt(setup.PageWidth)), new XAttribute(Fo + "page-height", Odf.Pt(setup.PageHeight)),
                new XAttribute(Style + "print-orientation", setup.Orientation == PageOrientation.Landscape ? "landscape" : "portrait"),
                new XAttribute(Fo + "margin-top", Odf.Pt(hasHeader ? Math.Min(furniture, setup.MarginTop) : setup.MarginTop)),
                new XAttribute(Fo + "margin-bottom", Odf.Pt(hasFooter ? Math.Min(furniture, setup.MarginBottom) : setup.MarginBottom)),
                new XAttribute(Fo + "margin-left", Odf.Pt(setup.MarginLeft)), new XAttribute(Fo + "margin-right", Odf.Pt(setup.MarginRight)));
            if (setup.Columns > 1)
                properties.Add(new XElement(Style + "columns", new XAttribute(Fo + "column-count", setup.Columns), new XAttribute(Fo + "column-gap", Odf.Pt(setup.ColumnSpacing)),
                    setup.LineBetween ? new XElement(Style + "column-sep", new XAttribute(Style + "width", "0.5pt"), new XAttribute(Style + "color", "#000000")) : null));
            if (section.Format.PageBorder is { } border)
            {
                var rule = $"{Odf.Pt(border.Width)} {(border.Style == BorderStyle.Double ? "double" : border.Style == BorderStyle.Dotted ? "dotted" : border.Style == BorderStyle.Dashed ? "dashed" : "solid")} {Odf.Colour(border.Colour) ?? "#000000"}";
                properties.Add(new XAttribute(Fo + "border-top", border.Has(BoxEdges.Top) ? rule : "none"), new XAttribute(Fo + "border-bottom", border.Has(BoxEdges.Bottom) ? rule : "none"),
                               new XAttribute(Fo + "border-left", border.Has(BoxEdges.Left) ? rule : "none"), new XAttribute(Fo + "border-right", border.Has(BoxEdges.Right) ? rule : "none"),
                               new XAttribute(Fo + "padding", Odf.Pt(border.FromText ? border.Top : 4)));
            }
            XElement Furniture(string kind, double gap) => new(Style + kind, new XElement(Style + "header-footer-properties",
                new XAttribute(Fo + "min-height", "0pt"), new XAttribute(Fo + (kind == "header-style" ? "margin-bottom" : "margin-top"), Odf.Pt(Math.Max(0, gap)))));
            return new XElement(Style + "page-layout", new XAttribute(Style + "name", name), properties,
                hasHeader ? Furniture("header-style", setup.MarginTop - furniture - 14) : null,
                hasFooter ? Furniture("footer-style", setup.MarginBottom - furniture - 14) : null);
        }

        private XElement MasterPage(string name, string layout, SectionRegion section)
        {
            var master = new XElement(Style + "master-page", new XAttribute(Style + "name", name), new XAttribute(Style + "page-layout-name", layout));
            if (name != "Standard") master.Add(new XAttribute(Style + "display-name", "Section " + (section.Index + 1)));
            var setup = section.Setup.Sanitized();
            var before = section.Index > 0 ? _sections[section.Index - 1] : null;
            if (!section.Header.IsEmpty || section.Format.OddEven || section.Format.DifferentFirst || before is { Header.IsEmpty: false }) master.Add(FurnitureElement("header", section.Header, setup));
            if (section.Format.OddEven && section.EvenHeader is { } evenHeader) master.Add(FurnitureElement("header-left", evenHeader, setup));
            if (section.Format.DifferentFirst) master.Add(FurnitureElement("header-first", section.FirstHeader, setup));
            if (!section.Footer.IsEmpty || section.Format.OddEven || section.Format.DifferentFirst || before is { Footer.IsEmpty: false }) master.Add(FurnitureElement("footer", section.Footer, setup));
            if (section.Format.OddEven && section.EvenFooter is { } evenFooter) master.Add(FurnitureElement("footer-left", evenFooter, setup));
            if (section.Format.DifferentFirst) master.Add(FurnitureElement("footer-first", section.FirstFooter, setup));
            return master;
        }

        /// <summary>A header or footer: its left, centre and right parts in one paragraph, a tab apart, fields as ODF's.</summary>
        private XElement FurnitureElement(string kind, PageFurniture furniture, PageSetup setup)
        {
            var style = Automatic("paragraph", "FP", "Standard", new XElement(Style + "paragraph-properties", new XElement(Style + "tab-stops",
                new XElement(Style + "tab-stop", new XAttribute(Style + "position", Odf.Pt(setup.ContentWidth / 2)), new XAttribute(Style + "type", "center")),
                new XElement(Style + "tab-stop", new XAttribute(Style + "position", Odf.Pt(setup.ContentWidth)), new XAttribute(Style + "type", "right")))),
                TextProperties(furniture.Format));
            var p = new XElement(Text + "p", new XAttribute(Text + "style-name", style));
            if (!furniture.IsEmpty)
            {
                Slot(furniture.Left);
                p.Add(new XElement(Text + "tab"));
                Slot(furniture.Center);
                p.Add(new XElement(Text + "tab"));
                Slot(furniture.Right);
            }
            return new XElement(Style + kind, p);

            void Slot(string template)
            {
                var at = 0;
                while (at < template.Length)
                {
                    var open = template.IndexOf('{', at);
                    var close = open >= 0 ? template.IndexOf('}', open) : -1;
                    if (open < 0 || close < 0) { p.Add(template[at..]); break; }
                    if (open > at) p.Add(template[at..open]);
                    var token = template[open..(close + 1)];
                    p.Add(token switch
                    {
                        PageFields.Page => new XElement(Text + "page-number", new XAttribute(Text + "select-page", "current"), "1"),
                        PageFields.PageCount => new XElement(Text + "page-count", "1"),
                        PageFields.Date => new XElement(Text + "date", DateTime.Now.ToShortDateString()),
                        PageFields.Time => new XElement(Text + "time", DateTime.Now.ToShortTimeString()),
                        PageFields.DocumentName => new XElement(Text + "file-name", new XAttribute(Text + "display", "name-and-extension"), _name),
                        _ => (object)token,
                    });
                    at = close + 1;
                }
            }
        }
    }
}
