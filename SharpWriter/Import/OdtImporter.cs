using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SharpWriter.Model;

namespace SharpWriter.Import;

/// <summary>
/// OpenDocument Text (Phase 56): a .odt from LibreOffice, Word or #Writer, read
/// as #Writer's own. Its styles resolved as ODF chains them (the default style,
/// then each style's parents, then a paragraph's or span's own automatic style);
/// headings, lists (to their level, numbered or bulleted as their list style
/// says), tables (merged cells, tables in cells), pictures (in the line or
/// floated), notes, links, comments, captions' numbers, index marks, date fields
/// and #Writer's equations; the page, its headers and footers, a new page's
/// master for a section, line numbering and hyphenation. Tracked changes are
/// read as they stand: inserted text kept, deleted text left out.
/// </summary>
public static class OdtImporter
{
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private static readonly XNamespace Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
    private static readonly XNamespace XLink = "http://www.w3.org/1999/xlink";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace Meta = "urn:oasis:names:tc:opendocument:xmlns:meta:1.0";
    private static readonly XNamespace Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private static readonly XNamespace Sw = "urn:sharpwriter:odt:1";

    /// <summary>Whether bytes are an OpenDocument text: a zip whose mimetype says so.</summary>
    public static bool LooksLikeOdt(byte[] data)
    {
        if (data.Length < 4 || data[0] != 'P' || data[1] != 'K') return false;
        try
        {
            using var zip = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read);
            var entry = zip.GetEntry("mimetype");
            if (entry == null) return zip.GetEntry("content.xml") != null && zip.GetEntry("word/document.xml") == null;
            using var reader = new StreamReader(entry.Open());
            return reader.ReadToEnd().Trim().StartsWith("application/vnd.oasis.opendocument.text", StringComparison.Ordinal);
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    public static TextDocument Read(byte[] data, PageSetup? defaultSetup = null)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read);
            return new Reader(zip, defaultSetup ?? PageSetup.Default).Read();
        }
        catch (InvalidDataException exception)
        {
            throw new FormatException("This is not an OpenDocument file: " + exception.Message, exception);
        }
        catch (System.Xml.XmlException exception)
        {
            throw new FormatException("This OpenDocument file is damaged: " + exception.Message, exception);
        }
    }

    private sealed class Reader
    {
        private readonly ZipArchive _zip;
        private readonly PageSetup _defaultSetup;
        private readonly XDocument _content;
        private readonly XDocument? _stylesPart;

        // Styles by family and name: the named ones (styles.xml), and each part's automatic ones.
        private readonly Dictionary<(string, string), XElement> _named = new();
        private readonly Dictionary<(string, string), XElement> _contentAutomatic = new();
        private readonly Dictionary<(string, string), XElement> _stylesAutomatic = new();
        private readonly Dictionary<string, XElement> _listStyles = new(StringComparer.Ordinal);
        private XElement? _defaultParagraph;

        private StyleSheet _sheet = StyleSheet.CreateDefault();
        private readonly Dictionary<string, string> _styleNames = new(StringComparer.Ordinal);   // ODF name to #Writer's
        private readonly Dictionary<string, ListDefinition> _lists = new(StringComparer.Ordinal);
        private readonly List<Paragraph> _body = new();
        private readonly List<(int Paragraph, string Master)> _masters = new();
        private readonly List<Comment> _comments = new();
        private readonly Dictionary<string, int> _commentIds = new(StringComparer.Ordinal);
        private readonly HashSet<int> _openComments = new();
        private int _tableId;
        private bool _hyphenate;

        public Reader(ZipArchive zip, PageSetup defaultSetup)
        {
            _zip = zip;
            _defaultSetup = defaultSetup;
            _content = Part("content.xml") ?? throw new FormatException("This OpenDocument file has no content.xml.");
            _stylesPart = Part("styles.xml");
        }

        private XDocument? Part(string name)
        {
            var entry = _zip.GetEntry(name);
            if (entry == null) return null;
            using var stream = entry.Open();
            return XDocument.Load(stream, LoadOptions.PreserveWhitespace);   // a space alone between two spans is a space
        }

        private byte[]? Bytes(string path)
        {
            var entry = _zip.GetEntry(path.TrimStart('.', '/'));
            if (entry == null) return null;
            using var stream = entry.Open();
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }

        public TextDocument Read()
        {
            LoadStyles();
            var text = _content.Root?.Element(Office + "body")?.Element(Office + "text");
            if (text != null) Block(text.Elements(), new Context(Automatic: _contentAutomatic));
            if (_body.Count == 0) _body.Add(new Paragraph(""));

            // The sections: one more at each paragraph that starts a new master page; the last is the document's.
            var masters = MasterPages();
            var firstMaster = masters.Keys.Contains("Standard") ? "Standard" : masters.Keys.FirstOrDefault() ?? "";
            var lineNumbers = LineNumbersOf();
            SectionFormat SectionOf(string master) => (masters.TryGetValue(master, out var f) ? f : new SectionFormat { Setup = _defaultSetup }) with { LineNumbers = lineNumbers };
            var current = firstMaster;
            foreach (var (paragraph, master) in _masters.Where(m => m.Paragraph > 0))
            {
                var end = paragraph - 1;
                _body[end] = _body[end].WithFormat(_body[end].Format with { SectionEnd = SectionOf(current) with { Break = SectionStart.NextPage } });
                current = master;
            }

            var document = new TextDocument(_body)
            {
                FinalSection = SectionOf(current),
                Styles = _sheet,
                Hyphenation = HyphenationSettings.Default with { Automatic = _hyphenate },
            };
            document.Comments = _comments;
            document.Properties = PropertiesOf();
            return document;
        }

        // ---- styles -------------------------------------------------------

        private void LoadStyles()
        {
            void Load(XElement? container, Dictionary<(string, string), XElement> into)
            {
                if (container == null) return;
                foreach (var style in container.Elements(Style + "style"))
                    if (style.Attribute(Style + "name")?.Value is { } name)
                        into[(style.Attribute(Style + "family")?.Value ?? "", name)] = style;
                foreach (var list in container.Elements(Text + "list-style"))
                    if (list.Attribute(Style + "name")?.Value is { } name) _listStyles[name] = list;
            }
            var styles = _stylesPart?.Root;
            Load(styles?.Element(Office + "styles"), _named);
            Load(styles?.Element(Office + "automatic-styles"), _stylesAutomatic);
            Load(_content.Root?.Element(Office + "automatic-styles"), _contentAutomatic);
            _defaultParagraph = styles?.Element(Office + "styles")?.Elements(Style + "default-style")
                .FirstOrDefault(s => s.Attribute(Style + "family")?.Value == "paragraph");
            _hyphenate = _defaultParagraph?.Element(Style + "text-properties")?.Attribute(Fo + "hyphenate")?.Value == "true";

            // The named paragraph styles as #Writer's: Standard is Normal; the rest by the names they show.
            foreach (var ((family, name), style) in _named)
            {
                if (family != "paragraph") continue;
                var display = name == "Standard" ? StyleSheet.NormalStyle : style.Attribute(Style + "display-name")?.Value ?? Decode(name);
                _styleNames[name] = display;
            }
            foreach (var ((family, name), style) in _named)
            {
                if (family != "paragraph" || !_styleNames.TryGetValue(name, out var display)) continue;
                var (character, paragraph) = Resolve(name, _named);
                var outline = int.TryParse(style.Attribute(Style + "default-outline-level")?.Value, out var level) ? Math.Clamp(level, 0, 9) : 0;
                var existing = _sheet.Contains(display) ? _sheet.Get(display) : new ParagraphStyle { Name = display };
                var next = style.Attribute(Style + "next-style-name")?.Value is { } n && _styleNames.TryGetValue(n, out var nn) ? nn : existing.NextStyle;
                _sheet = _sheet.With(existing with
                {
                    Character = character,
                    Paragraph = paragraph with { StyleName = display },
                    OutlineLevel = outline > 0 ? outline : existing.OutlineLevel,
                    NextStyle = next,
                });
            }
        }

        /// <summary>A style name as it shows: LibreOffice's _20_ is a space.</summary>
        private static string Decode(string name) => Regex.Replace(name, "_([0-9a-fA-F]{1,4})_", m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());

        private XElement? Find(string family, string? name, Dictionary<(string, string), XElement> automatic) =>
            name == null ? null : automatic.TryGetValue((family, name), out var a) ? a : _named.TryGetValue((family, name), out var n) ? n : null;

        /// <summary>A paragraph style resolved: the default style's, then each parent's from the furthest, then its own.</summary>
        private (CharacterFormat Character, ParagraphFormat Paragraph) Resolve(string? name, Dictionary<(string, string), XElement> automatic)
        {
            var chain = new List<XElement>();
            var style = Find("paragraph", name, automatic);
            for (var depth = 0; style != null && depth < 20; depth++)
            {
                chain.Insert(0, style);
                style = Find("paragraph", style.Attribute(Style + "parent-style-name")?.Value, automatic);
            }
            var character = CharacterFormat.Default;
            var paragraph = ParagraphFormat.Default;
            if (_defaultParagraph != null)
            {
                character = ApplyText(character, _defaultParagraph.Element(Style + "text-properties"));
                paragraph = ApplyParagraph(paragraph, _defaultParagraph.Element(Style + "paragraph-properties"));
            }
            foreach (var s in chain)
            {
                character = ApplyText(character, s.Element(Style + "text-properties"));
                paragraph = ApplyParagraph(paragraph, s.Element(Style + "paragraph-properties"));
                if (s.Element(Style + "text-properties")?.Attribute(Fo + "hyphenate")?.Value is { } h) paragraph = paragraph with { NoHyphenation = h == "false" };
            }
            return (character, paragraph);
        }

        /// <summary>A span's lettering: its text style's, and its parents', over the paragraph's.</summary>
        private CharacterFormat ResolveText(CharacterFormat under, string? name, Dictionary<(string, string), XElement> automatic)
        {
            var chain = new List<XElement>();
            var style = Find("text", name, automatic);
            for (var depth = 0; style != null && depth < 20; depth++)
            {
                chain.Insert(0, style);
                style = Find("text", style.Attribute(Style + "parent-style-name")?.Value, automatic);
            }
            foreach (var s in chain) under = ApplyText(under, s.Element(Style + "text-properties"));
            return under;
        }

        private static string? Attr(XElement? e, XName name) => e?.Attribute(name)?.Value;

        /// <summary>A length in points: pt, in, cm, mm, pc, px; a bare number as points.</summary>
        private static double? Points(string? length)
        {
            if (string.IsNullOrWhiteSpace(length)) return null;
            var match = Regex.Match(length.Trim(), @"^(-?[\d.]+)\s*(pt|in|cm|mm|pc|px)?$");
            if (!match.Success || !double.TryParse(match.Groups[1].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var v)) return null;
            return match.Groups[2].Value switch { "in" => v * 72, "cm" => v * 72 / 2.54, "mm" => v * 72 / 25.4, "pc" => v * 12, "px" => v * 0.75, _ => v };
        }

        private static string? Hex(string? colour) => colour is { Length: 7 } && colour[0] == '#' ? colour.ToUpperInvariant() : null;

        private static CharacterFormat ApplyText(CharacterFormat f, XElement? p)
        {
            if (p == null) return f;
            if ((Attr(p, Style + "font-name") ?? Attr(p, Fo + "font-family")) is { Length: > 0 } font) f = f with { FontFamily = font.Trim('\'', '"') };
            if (Attr(p, Fo + "font-size") is { } size)
            {
                if (size.EndsWith('%') && double.TryParse(size[..^1], NumberStyles.Number, CultureInfo.InvariantCulture, out var percent)) f = f with { FontSize = f.FontSize * percent / 100 };
                else if (Points(size) is { } points and > 0) f = f with { FontSize = points };
            }
            if (Attr(p, Fo + "font-weight") is { } weight) f = f with { Bold = weight is "bold" or "600" or "700" or "800" or "900" };
            if (Attr(p, Fo + "font-style") is { } style) f = f with { Italic = style is "italic" or "oblique" };
            if (Attr(p, Style + "text-underline-style") is { } underline)
            {
                var on = underline != "none";
                var kind = Attr(p, Style + "text-underline-type") == "double" ? UnderlineStyle.Double
                    : Attr(p, Style + "text-underline-mode") == "skip-white-space" ? UnderlineStyle.Words
                    : underline switch { "dotted" => UnderlineStyle.Dotted, "dash" or "long-dash" or "dot-dash" => UnderlineStyle.Dashed, "wave" => UnderlineStyle.Wavy, _ => Attr(p, Style + "text-underline-width") == "bold" ? UnderlineStyle.Thick : UnderlineStyle.Single };
                f = f with { Underline = on, UnderlineStyle = on ? kind : f.UnderlineStyle, UnderlineColour = Hex(Attr(p, Style + "text-underline-color")) ?? (on ? "" : f.UnderlineColour) };
            }
            if (Attr(p, Style + "text-line-through-style") is { } strike) f = f with { Strikethrough = strike != "none" };
            if (Hex(Attr(p, Fo + "color")) is { } colour) f = f with { Foreground = colour };
            if (Attr(p, Fo + "background-color") is { } background) f = f with { Highlight = Hex(background) };
            if (Attr(p, Style + "text-position") is { } position)
            {
                var first = position.Split(' ')[0];
                f = f with
                {
                    Position = first == "super" || (double.TryParse(first.TrimEnd('%'), NumberStyles.Number, CultureInfo.InvariantCulture, out var up) && up > 0) ? VerticalPosition.Superscript
                             : first == "sub" || up < 0 ? VerticalPosition.Subscript : VerticalPosition.Normal,
                };
            }
            if (Attr(p, Fo + "font-variant") is { } variant) f = f with { SmallCaps = variant == "small-caps" };
            if (Attr(p, Fo + "text-transform") is { } transform) f = f with { AllCaps = transform == "uppercase" };
            if (Attr(p, Text + "display") is { } display) f = f with { Hidden = display == "none" };
            return f;
        }

        private static ParagraphFormat ApplyParagraph(ParagraphFormat f, XElement? p)
        {
            if (p == null) return f;
            if (Attr(p, Fo + "text-align") is { } align)
                f = f with
                {
                    Alignment = align switch { "center" => ParagraphAlignment.Center, "end" or "right" => ParagraphAlignment.Right, "justify" => ParagraphAlignment.Justify, _ => ParagraphAlignment.Left },
                };
            if (Points(Attr(p, Fo + "margin-left")) is { } left) f = f with { IndentLeft = Math.Max(0, left) };
            if (Points(Attr(p, Fo + "margin-right")) is { } right) f = f with { IndentRight = Math.Max(0, right) };
            if (Points(Attr(p, Fo + "text-indent")) is { } indent) f = f with { FirstLineIndent = indent };
            if (Points(Attr(p, Fo + "margin-top")) is { } top) f = f with { SpaceBefore = Math.Max(0, top) };
            if (Points(Attr(p, Fo + "margin-bottom")) is { } bottom) f = f with { SpaceAfter = Math.Max(0, bottom) };
            if (Attr(p, Fo + "line-height") is { } line)
            {
                if (line.EndsWith('%') && double.TryParse(line[..^1], NumberStyles.Number, CultureInfo.InvariantCulture, out var percent))
                    f = f with { LineRule = LineSpacingRule.Multiple, LineSpacing = Math.Max(0.5, percent / 100) };
                else if (Points(line) is { } exactly) f = f with { LineRule = LineSpacingRule.Exactly, LinePoints = exactly };
            }
            if (Points(Attr(p, Style + "line-height-at-least")) is { } least) f = f with { LineRule = LineSpacingRule.AtLeast, LinePoints = least };
            if (Attr(p, Fo + "keep-with-next") is { } keepNext) f = f with { KeepWithNext = keepNext == "always" };
            if (Attr(p, Fo + "keep-together") is { } keep) f = f with { KeepTogether = keep == "always" };
            if (Attr(p, Fo + "widows") is { } widows) f = f with { WidowControl = widows != "0" };
            if (Attr(p, Text + "number-lines") is { } lines) f = f with { SuppressLineNumbers = lines == "false" };
            if (Attr(p, Fo + "break-before") is { } before) f = f with { BreakBefore = before == "page" ? BreakKind.Page : before == "column" ? BreakKind.Column : BreakKind.None };

            // Borders and shading, as a box: the sides ruled, the first rule's width, style and colour.
            string? Side(string name) => Attr(p, Fo + ("border-" + name)) ?? Attr(p, Fo + "border");
            var sides = new[] { ("top", BoxEdges.Top), ("bottom", BoxEdges.Bottom), ("left", BoxEdges.Left), ("right", BoxEdges.Right) }
                .Where(s => Side(s.Item1) is { } b && b != "none").ToList();
            var fill = Hex(Attr(p, Fo + "background-color"));
            if (sides.Count > 0 || fill != null)
            {
                var rule = sides.Count > 0 ? Side(sides[0].Item1)!.Split(' ', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>();
                f = f with
                {
                    Box = new ParagraphBox
                    {
                        Edges = sides.Aggregate(BoxEdges.None, (all, s) => all | s.Item2),
                        BorderWidth = sides.Count > 0 ? rule.Select(Points).FirstOrDefault(v => v != null) ?? 0.75 : 0,
                        Border = rule.Select(Hex).FirstOrDefault(c => c != null) ?? "#000000",
                        Style = rule.Contains("double") ? BorderStyle.Double : rule.Contains("dotted") ? BorderStyle.Dotted : rule.Contains("dashed") ? BorderStyle.Dashed : BorderStyle.Single,
                        Fill = fill ?? "",
                    },
                };
            }
            if (p.Element(Style + "tab-stops") is { } tabs)
            {
                var stops = TabStops.None;
                foreach (var tab in tabs.Elements(Style + "tab-stop"))
                {
                    if (Points(Attr(tab, Style + "position")) is not { } at) continue;
                    var kind = Attr(tab, Style + "type") switch { "center" => TabAlignment.Center, "right" => TabAlignment.Right, "char" => TabAlignment.Decimal, _ => TabAlignment.Left };
                    var leader = Attr(tab, Style + "leader-text") switch { "." => TabLeader.Dots, "-" => TabLeader.Dashes, "_" => TabLeader.Line, _ => Attr(tab, Style + "leader-style") is "dotted" ? TabLeader.Dots : Attr(tab, Style + "leader-style") is "solid" ? TabLeader.Line : Attr(tab, Style + "leader-style") is "dash" ? TabLeader.Dashes : TabLeader.None };
                    stops = stops.With(new TabStop(Math.Max(0, at + f.IndentLeft * 0), kind, leader));
                }
                f = f with { Tabs = stops.Count > 0 ? stops : null };
            }
            if (p.Element(Style + "drop-cap") is { } drop && int.TryParse(Attr(drop, Style + "lines"), out var dropLines) && dropLines > 1)
                f = f with { DropCap = new DropCap(DropCapKind.Dropped, Math.Clamp(dropLines, 2, DropCap.MaximumLines), Points(Attr(drop, Style + "distance")) ?? 0) };
            return f;
        }

        // ---- the body -----------------------------------------------------

        /// <summary>Where the reader is: which styles a name may be, the list it is in and its level, the table levels around it.</summary>
        private sealed record Context(Dictionary<(string, string), XElement> Automatic, string? ListStyle = null, int ListLevel = -1, IReadOnlyList<TableLevel>? Tables = null);

        private void Block(IEnumerable<XElement> elements, Context context, List<Paragraph>? into = null)
        {
            into ??= _body;
            foreach (var element in elements)
            {
                var local = element.Name;
                if (local == Text + "p" || local == Text + "h") into.Add(ParagraphOf(element, context, listItem: false));
                else if (local == Text + "list") List(element, context, into);
                else if (local == Table + "table") into.AddRange(TableOf(element, context));
                else if (local == Text + "section" || local == Text + "index-body" || local == Text + "soft-page-break") Block(element.Elements(), context, into);
                else if (local.LocalName is "table-of-content" or "alphabetical-index" or "illustration-index" or "table-index" or "user-index" or "object-index" or "bibliography")
                    Block(element.Elements(Text + "index-body"), context, into);
            }
        }

        private void List(XElement list, Context context, List<Paragraph> into)
        {
            var style = Attr(list, Text + "style-name") ?? context.ListStyle;
            var level = context.ListLevel + 1;
            foreach (var item in list.Elements())
            {
                if (item.Name != Text + "list-item" && item.Name != Text + "list-header") continue;
                var first = item.Name == Text + "list-item";
                foreach (var child in item.Elements())
                {
                    if (child.Name == Text + "p" || child.Name == Text + "h")
                    {
                        into.Add(ParagraphOf(child, context with { ListStyle = style, ListLevel = level }, listItem: first));
                        first = false;
                    }
                    else if (child.Name == Text + "list") List(child, context with { ListStyle = style, ListLevel = level }, into);
                    else Block(new[] { child }, context, into);
                }
            }
        }

        /// <summary>A list style as a #Writer list definition: each level's number form, its prefix and suffix, the levels it shows, its indents.</summary>
        private ListDefinition? DefinitionOf(string? name)
        {
            if (name == null || !_listStyles.TryGetValue(name, out var style)) return null;
            if (_lists.TryGetValue(name, out var known)) return known;
            var levels = new List<ListLevelFormat>();
            for (var level = 1; level <= 9; level++)
            {
                var element = style.Elements().FirstOrDefault(e => Attr(e, Text + "level") == level.ToString(CultureInfo.InvariantCulture));
                var alignment = element?.Element(Style + "list-level-properties")?.Element(Style + "list-level-label-alignment");
                var textAt = Points(Attr(alignment, Fo + "margin-left")) ?? level * ParagraphFormat.ListIndentPerLevel;
                var numberAt = textAt + (Points(Attr(alignment, Fo + "text-indent")) ?? -ParagraphFormat.ListIndentPerLevel);
                if (element?.Name == Text + "list-level-style-bullet")
                {
                    levels.Add(new ListLevelFormat { Style = ListNumberStyle.Bullet, Pattern = Attr(element, Text + "bullet-char") is { Length: > 0 } c ? c : "•", TextAt = textAt, NumberAt = Math.Max(0, numberAt) });
                    continue;
                }
                var format = Attr(element, Style + "num-format") ?? "1";
                var shown = int.TryParse(Attr(element, Text + "display-levels"), out var d) ? Math.Clamp(d, 1, level) : 1;
                var pattern = (Attr(element, Style + "num-prefix") ?? "") + string.Join(".", Enumerable.Range(level - shown + 1, shown).Select(l => "%" + l)) + (Attr(element, Style + "num-suffix") ?? "");
                levels.Add(new ListLevelFormat
                {
                    Style = format switch { "a" => ListNumberStyle.LowerLetter, "A" => ListNumberStyle.UpperLetter, "i" => ListNumberStyle.LowerRoman, "I" => ListNumberStyle.UpperRoman, "" => ListNumberStyle.None, _ => ListNumberStyle.Decimal },
                    Pattern = pattern,
                    Start = int.TryParse(Attr(element, Text + "start-value"), out var start) ? start : 1,
                    TextAt = textAt,
                    NumberAt = Math.Max(0, numberAt),
                });
            }
            var definition = new ListDefinition { Id = "odt-" + name, Levels = levels };
            _lists[name] = definition;
            _sheet = _sheet.WithList(definition);
            return definition;
        }

        private Paragraph ParagraphOf(XElement element, Context context, bool listItem)
        {
            var styleName = Attr(element, Text + "style-name");
            var (character, format) = Resolve(styleName, context.Automatic);
            // Its named style: the first in its chain that is one.
            var named = styleName;
            for (var depth = 0; named != null && !_styleNames.ContainsKey(named) && depth < 20; depth++)
                named = Attr(Find("paragraph", named, context.Automatic), Style + "parent-style-name");
            format = format with { StyleName = named != null && _styleNames.TryGetValue(named, out var display) ? display : StyleSheet.NormalStyle };
            if (Find("paragraph", styleName, context.Automatic) is { } own && Attr(own, Style + "master-page-name") is { Length: > 0 } master && context.Tables == null)
            {
                _masters.Add((_body.Count, master));
                format = format with { BreakBefore = BreakKind.None };
            }
            if (_body.Count == 0 && context.Tables == null && format.BreakBefore == BreakKind.Page) format = format with { BreakBefore = BreakKind.None };

            // A list item: its list's definition, its level.
            var listStyle = context.ListStyle ?? Attr(Find("paragraph", styleName, context.Automatic), Style + "list-style-name");
            if (context.ListLevel >= 0 && listItem && DefinitionOf(listStyle) is { } definition)
                format = format with
                {
                    List = definition.IsBulleted ? ListKind.Bullet : ListKind.Number,
                    ListLevel = Math.Clamp(context.ListLevel, 0, 8),
                    ListId = definition.Id,
                };
            if (context.Tables is { } tables) format = format.WithTableLevels(tables.ToArray());

            var runs = new List<Run>();
            var state = new InlineState(context.Automatic);
            Inline(element.Nodes(), character, null, runs, state);
            return new Paragraph(runs, format);
        }

        private sealed class InlineState
        {
            public InlineState(Dictionary<(string, string), XElement> automatic) => Automatic = automatic;
            public Dictionary<(string, string), XElement> Automatic { get; }
            public bool LastWasSpace = true;   // ODF drops white space at a paragraph's start
            public int Footnotes, Endnotes;
        }

        private string? CommentsNow() => _openComments.Count == 0 ? null : string.Join(' ', _openComments.OrderBy(i => i));

        private void Inline(IEnumerable<XNode> nodes, CharacterFormat format, string? link, List<Run> runs, InlineState state)
        {
            CharacterFormat Now() => format with { Link = link, Comments = CommentsNow() };
            void Add(string text)
            {
                if (text.Length == 0) return;
                runs.Add(new Run(text, Now()));
                state.LastWasSpace = text[^1] == ' ';
            }
            foreach (var node in nodes)
            {
                if (node is XText xtext)
                {
                    // XML's white space, as ODF reads it: a run of it is one space.
                    var collapsed = Regex.Replace(xtext.Value, @"[ \t\r\n]+", " ");
                    if (state.LastWasSpace) collapsed = collapsed.TrimStart(' ');
                    Add(collapsed);
                    continue;
                }
                if (node is not XElement e) continue;
                var name = e.Name;
                if (name == Text + "s") { Add(new string(' ', int.TryParse(Attr(e, Text + "c"), out var c) ? Math.Clamp(c, 1, 1000) : 1)); continue; }
                if (name == Text + "tab") { Add("\t"); state.LastWasSpace = false; continue; }
                if (name == Text + "line-break") { Add(TextDocument.LineBreak.ToString()); state.LastWasSpace = true; continue; }
                if (name == Text + "span") { Inline(e.Nodes(), ResolveText(format, Attr(e, Text + "style-name"), state.Automatic), link, runs, state); continue; }
                if (name == Text + "a") { Inline(e.Nodes(), ResolveText(format, Attr(e, Text + "style-name"), state.Automatic), Attr(e, XLink + "href"), runs, state); continue; }
                if (name == Text + "note")
                {
                    var kind = Attr(e, Text + "note-class") == "endnote" ? NoteKind.Endnote : NoteKind.Footnote;
                    var paragraphs = new List<Paragraph>();
                    Block(e.Element(Text + "note-body")?.Elements() ?? Enumerable.Empty<XElement>(), new Context(state.Automatic), paragraphs);
                    runs.Add(Run.ForNote(new NoteContent { Kind = kind, Paragraphs = paragraphs.Count > 0 ? paragraphs.Select(p => p.WithFormat(p.Format with { List = ListKind.None })).ToList() : new List<Paragraph> { new("") } }, Now()));
                    state.LastWasSpace = false;
                    continue;
                }
                if (name == Draw + "frame") { Frame(e, Now(), runs); state.LastWasSpace = false; continue; }
                if (name == Text + "sequence")
                {
                    var label = Attr(e, Sw + "label") ?? Attr(e, Text + "name") ?? "Figure";
                    var numbering = Attr(e, Style + "num-format") switch
                    {
                        "i" => PageNumberFormat.LowerRoman, "I" => PageNumberFormat.UpperRoman, "a" => PageNumberFormat.LowerLetter, "A" => PageNumberFormat.UpperLetter, _ => PageNumberFormat.Decimal,
                    };
                    runs.Add(Run.ForSequence(new SequenceContent(label, numbering), Now()));
                    state.LastWasSpace = false;
                    continue;
                }
                if (name == Text + "alphabetical-index-mark")
                {
                    var levels = new[] { Attr(e, Text + "key1"), Attr(e, Text + "key2"), Attr(e, Text + "string-value") }.Where(s => !string.IsNullOrEmpty(s));
                    var entry = string.Join(":", levels);
                    if (entry.Length > 0) runs.Add(Run.ForIndexMark(new IndexMarkContent(entry, Attr(e, Sw + "see")), Now()));
                    continue;
                }
                if (name.LocalName is "date" or "time" or "creation-date" or "modification-date" && name.Namespace == Text)
                {
                    var kind = name.LocalName switch { "time" => DateFieldKind.Time, "creation-date" => DateFieldKind.CreateDate, "modification-date" => DateFieldKind.SaveDate, _ => DateFieldKind.Date };
                    // A date fixed at a value is the words it shows.
                    if (Attr(e, Text + "fixed") == "true") Add(e.Value);
                    else
                    {
                        // Its picture: #Writer's own, else from its ODF data style (Word's are), else the field's default.
                        var picture = Attr(e, Sw + "picture") ?? OdfDates.Picture(DataStyle(Attr(e, Style + "data-style-name"), state.Automatic)) ?? "";
                        if (picture == DateFields.DefaultPicture(kind)) picture = "";
                        runs.Add(Run.ForDateField(new DateFieldContent(kind, picture), Now()));
                    }
                    state.LastWasSpace = false;
                    continue;
                }
                if (name == Office + "annotation")
                {
                    var id = _comments.Count == 0 ? 1 : _comments.Max(m => m.Id) + 1;
                    var author = e.Element(Dc + "creator")?.Value ?? "";
                    var date = DateTime.TryParse(e.Element(Dc + "date")?.Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var d) ? d : DateTime.Now;
                    var text = string.Join("\n", e.Elements(Text + "p").Select(p => p.Value));
                    _comments.Add(new Comment { Id = id, Author = author, Date = date, Text = text });
                    if (Attr(e, Office + "name") is { } commentName)
                    {
                        _commentIds[commentName] = id;
                        _openComments.Add(id);
                    }
                    continue;
                }
                if (name == Office + "annotation-end")
                {
                    if (Attr(e, Office + "name") is { } ended && _commentIds.TryGetValue(ended, out var id)) _openComments.Remove(id);
                    continue;
                }
                // Changes tracked: their marks are nothing; what was deleted is kept apart and left out.
                if (name.LocalName is "change" or "change-start" or "change-end" or "bookmark" or "bookmark-start" or "bookmark-end" or "reference-mark" or "reference-mark-start" or "reference-mark-end" or "soft-page-break") continue;
                // Anything else: its text, in the lettering around it (a field's result, a ruby, a meta).
                Inline(e.Nodes(), format, link, runs, state);
            }
        }

        /// <summary>An ODF data style by name: the part's automatic ones, else the named ones.</summary>
        private XElement? DataStyle(string? name, Dictionary<(string, string), XElement> automatic)
        {
            if (name == null) return null;
            var container = automatic == _contentAutomatic ? _content.Root?.Element(Office + "automatic-styles") : _stylesPart?.Root?.Element(Office + "automatic-styles");
            bool Named(XElement e) => (string?)e.Attribute(Style + "name") == name && e.Name.Namespace == OdfDates.Namespace;
            return container?.Elements().FirstOrDefault(Named) ?? _stylesPart?.Root?.Element(Office + "styles")?.Elements().FirstOrDefault(Named);
        }

        /// <summary>A frame: a picture (in the line, or floated to a side), or #Writer's equation drawn as one.</summary>
        private void Frame(XElement frame, CharacterFormat format, List<Run> runs)
        {
            if (Attr(frame, Sw + "latex") is { Length: > 0 } latex)
            {
                runs.Add(Run.ForEquation(new EquationContent { Latex = latex, Display = Attr(frame, Sw + "display") == "true" }, format));
                return;
            }
            var image = frame.Element(Draw + "image");
            if (image == null)
            {
                // A text box: its paragraphs' words, in the line.
                if (frame.Element(Draw + "text-box") is { } box)
                    runs.Add(new Run(string.Join(" ", box.Descendants(Text + "p").Select(p => p.Value)), format));
                return;
            }
            if (Attr(image, XLink + "href") is not { } href || Bytes(href) is not { Length: > 0 } bytes) return;
            var extension = Path.GetExtension(href).TrimStart('.').ToLowerInvariant();
            var kind = extension switch { "jpg" or "jpeg" => "jpeg", "gif" => "gif", "bmp" => "bmp", "png" => "png", _ => null };
            if (kind == null) return;
            var (pixelWidth, pixelHeight) = ImageSize.Of(bytes, kind);
            if (pixelWidth <= 0 || pixelHeight <= 0) return;
            var natural = ImageContent.NaturalSize(pixelWidth, pixelHeight);
            var graphic = Find("graphic", Attr(frame, Draw + "style-name"), _contentAutomatic)?.Element(Style + "graphic-properties");
            var floated = Attr(frame, Text + "anchor-type") is "paragraph" or "char" && Attr(graphic, Style + "wrap") is "left" or "right" or "parallel" or "dynamic";
            runs.Add(Run.ForImage(new ImageContent
            {
                Data = Convert.ToBase64String(bytes),
                Format = kind,
                PixelWidth = pixelWidth,
                PixelHeight = pixelHeight,
                Width = Math.Clamp(Points(Attr(frame, Svg + "width")) ?? natural.Width, 4, 4000),
                Height = Math.Clamp(Points(Attr(frame, Svg + "height")) ?? natural.Height, 4, 4000),
                AltText = frame.Element(Svg + "desc")?.Value ?? frame.Element(Svg + "title")?.Value ?? "",
                Wrap = !floated ? ImageWrap.None : Attr(graphic, Style + "horizontal-pos") is "right" or "outside" ? ImageWrap.Right : ImageWrap.Left,
            }, format));
        }

        /// <summary>A table: its rows (header rows first), its cells' spans and widths; a cell's paragraphs a table level deeper.</summary>
        private IEnumerable<Paragraph> TableOf(XElement table, Context context)
        {
            var columns = new List<double>();
            foreach (var column in table.Descendants(Table + "table-column").Where(c => c.Ancestors(Table + "table").First() == table))
            {
                var repeat = int.TryParse(Attr(column, Table + "number-columns-repeated"), out var r) ? Math.Clamp(r, 1, 64) : 1;
                var width = Points(Attr(Find("table-column", Attr(column, Table + "style-name"), context.Automatic)?.Element(Style + "table-column-properties"), Style + "column-width")) ?? 0;
                for (var k = 0; k < repeat; k++) columns.Add(width);
            }
            var headerRows = table.Element(Table + "table-header-rows")?.Elements(Table + "table-row").ToList() ?? new List<XElement>();
            var rows = headerRows.Concat(table.Elements(Table + "table-row")).Concat(table.Elements(Table + "table-rows").Elements(Table + "table-row")).ToList();
            if (rows.Count == 0) yield break;
            var columnCount = Math.Max(columns.Count, rows.Max(r => r.Elements().Where(c => c.Name == Table + "table-cell" || c.Name == Table + "covered-table-cell")
                .Sum(c => int.TryParse(Attr(c, Table + "number-columns-repeated"), out var n) ? Math.Clamp(n, 1, 64) : 1)));
            columnCount = Math.Clamp(columnCount, 1, TableOperations.MaxColumns);

            // The first cell's look for the table's rules and padding.
            var firstCell = rows[0].Element(Table + "table-cell");
            var cellProperties = Find("table-cell", Attr(firstCell, Table + "style-name"), context.Automatic)?.Element(Style + "table-cell-properties");
            var rule = (Attr(cellProperties, Fo + "border") ?? Attr(cellProperties, Fo + "border-top") ?? "none").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var shade = Hex(Attr(cellProperties, Fo + "background-color"));
            var format = new TableFormat
            {
                Id = ++_tableId,
                RowCount = rows.Count,
                ColumnCount = columnCount,
                ColumnWidths = columns.Count == columnCount && columns.All(w => w > 0) ? columns : new List<double>(),
                BorderWidth = rule.Contains("none") ? 0 : rule.Select(Points).FirstOrDefault(v => v != null) ?? 0.75,
                BorderColor = rule.Select(Hex).FirstOrDefault(c => c != null) ?? "#000000",
                CellPadding = Math.Clamp(Points(Attr(cellProperties, Fo + "padding-left") ?? Attr(cellProperties, Fo + "padding")) ?? 4, 0, 36),
                CellPaddingVertical = Points(Attr(cellProperties, Fo + "padding-top")) is { } vertical ? Math.Clamp(vertical, 0, 36) : null,
                HeaderRows = headerRows.Count,
                HeaderShading = headerRows.Count > 0 && shade != null ? shade : "",
            };
            // Each row's height (Phase 60): row-height exactly, min-row-height at least.
            var heights = rows.Select(row => Find("table-row", Attr(row, Table + "style-name"), context.Automatic)?.Element(Style + "table-row-properties") is { } properties
                ? Points(Attr(properties, Style + "row-height")) is { } exact ? -Math.Min(exact, 1584)
                  : Points(Attr(properties, Style + "min-row-height")) is { } least ? Math.Min(least, 1584) : 0
                : 0).ToList();
            if (heights.Any(h => h != 0)) format = format with { RowHeights = heights };
            // The full width of the text: fitted to the window (Phase 61).
            if (Attr(Find("table", Attr(table, Table + "style-name"), context.Automatic)?.Element(Style + "table-properties"), Style + "rel-width") == "100%")
                format = format with { Fit = TableFit.Window };
            for (var r = 0; r < rows.Count; r++)
            {
                var c = 0;
                foreach (var cell in rows[r].Elements())
                {
                    var repeat = int.TryParse(Attr(cell, Table + "number-columns-repeated"), out var n) ? Math.Clamp(n, 1, 64) : 1;
                    if (cell.Name == Table + "covered-table-cell") { c += repeat; continue; }
                    if (cell.Name != Table + "table-cell") continue;
                    for (var k = 0; k < repeat && c < columnCount; k++, c++)
                    {
                        var reference = new TableCellRef
                        {
                            Row = r,
                            Column = c,
                            RowSpan = Math.Clamp(int.TryParse(Attr(cell, Table + "number-rows-spanned"), out var rs) ? rs : 1, 1, rows.Count - r),
                            ColumnSpan = Math.Clamp(int.TryParse(Attr(cell, Table + "number-columns-spanned"), out var cs) ? cs : 1, 1, columnCount - c),
                        };
                        var levels = (context.Tables ?? Array.Empty<TableLevel>()).Append(new TableLevel(format, reference)).ToList();
                        var paragraphs = new List<Paragraph>();
                        Block(cell.Elements(), context with { Tables = levels, ListLevel = -1, ListStyle = null }, paragraphs);
                        if (paragraphs.Count == 0) paragraphs.Add(new Paragraph(Array.Empty<Run>(), ParagraphFormat.Default.WithTableLevels(levels.ToArray())));
                        foreach (var p in paragraphs) yield return p;
                    }
                }
            }
        }

        // ---- the page ------------------------------------------------------

        /// <summary>Each master page as a section's format: its page layout, its headers and footers.</summary>
        private Dictionary<string, SectionFormat> MasterPages()
        {
            var result = new Dictionary<string, SectionFormat>(StringComparer.Ordinal);
            var masters = _stylesPart?.Root?.Element(Office + "master-styles")?.Elements(Style + "master-page") ?? Enumerable.Empty<XElement>();
            var layouts = (_stylesPart?.Root?.Element(Office + "automatic-styles")?.Elements(Style + "page-layout") ?? Enumerable.Empty<XElement>())
                .Where(l => Attr(l, Style + "name") != null).ToDictionary(l => Attr(l, Style + "name")!, StringComparer.Ordinal);
            foreach (var master in masters)
            {
                if (Attr(master, Style + "name") is not { } name) continue;
                var layout = Attr(master, Style + "page-layout-name") is { } l && layouts.TryGetValue(l, out var found) ? found : null;
                var properties = layout?.Element(Style + "page-layout-properties");
                double Furniture(string kind)
                {
                    var p = layout?.Element(Style + kind)?.Element(Style + "header-footer-properties");
                    if (p == null) return 0;
                    var height = Points(Attr(p, Fo + "min-height")) ?? Points(Attr(p, Svg + "height")) ?? 0;
                    var gap = Points(Attr(p, Fo + (kind == "header-style" ? "margin-bottom" : "margin-top"))) ?? 0;
                    return Math.Max(height, 14) + gap;   // the header's line, at least, and its gap
                }
                var hasHeader = master.Element(Style + "header") != null;
                var hasFooter = master.Element(Style + "footer") != null;
                var setup = ImportedPage.From(_defaultSetup,
                    Points(Attr(properties, Fo + "page-width")), Points(Attr(properties, Fo + "page-height")),
                    Points(Attr(properties, Fo + "margin-left")), Points(Attr(properties, Fo + "margin-right")),
                    (Points(Attr(properties, Fo + "margin-top")) ?? 72) + (hasHeader ? Furniture("header-style") : 0),
                    (Points(Attr(properties, Fo + "margin-bottom")) ?? 72) + (hasFooter ? Furniture("footer-style") : 0));
                if (properties?.Element(Style + "columns") is { } cols && int.TryParse(Attr(cols, Fo + "column-count"), out var count) && count > 1)
                    setup = (setup with
                    {
                        Columns = count,
                        ColumnSpacing = Points(Attr(cols, Fo + "column-gap")) ?? 36,
                        LineBetween = cols.Element(Style + "column-sep") != null,
                    }).Sanitized();
                var evenHeader = master.Element(Style + "header-left");
                var evenFooter = master.Element(Style + "footer-left");
                var firstHeader = master.Element(Style + "header-first");
                var firstFooter = master.Element(Style + "footer-first");
                var oddEven = evenHeader != null || evenFooter != null;
                var differentFirst = firstHeader != null || firstFooter != null;
                result[name] = new SectionFormat
                {
                    Setup = setup,
                    Header = FurnitureOf(master.Element(Style + "header")),
                    Footer = FurnitureOf(master.Element(Style + "footer")),
                    OddEven = oddEven,
                    EvenHeader = oddEven ? FurnitureOf(evenHeader) : null,
                    EvenFooter = oddEven ? FurnitureOf(evenFooter) : null,
                    DifferentFirst = differentFirst,
                    FirstHeader = differentFirst ? FurnitureOf(firstHeader) : null,
                    FirstFooter = differentFirst ? FurnitureOf(firstFooter) : null,
                    PageBorder = PageBorderOf(properties),
                };
            }
            return result;
        }

        /// <summary>A page border from a page layout's fo:border: the sides ruled, as from the text.</summary>
        private static PageBorder? PageBorderOf(XElement? properties)
        {
            if (properties == null) return null;
            string? Side(string name) => Attr(properties, Fo + ("border-" + name)) ?? Attr(properties, Fo + "border");
            var sides = new[] { ("top", BoxEdges.Top), ("bottom", BoxEdges.Bottom), ("left", BoxEdges.Left), ("right", BoxEdges.Right) }
                .Where(s => Side(s.Item1) is { } b && b != "none").ToList();
            if (sides.Count == 0) return null;
            var rule = Side(sides[0].Item1)!.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var padding = Points(Attr(properties, Fo + "padding")) ?? 4;
            return new PageBorder
            {
                Edges = sides.Aggregate(BoxEdges.None, (all, s) => all | s.Item2),
                Width = rule.Select(Points).FirstOrDefault(v => v != null) ?? 0.5,
                Colour = rule.Select(Hex).FirstOrDefault(c => c != null) ?? "#000000",
                Style = rule.Contains("double") ? BorderStyle.Double : rule.Contains("dotted") ? BorderStyle.Dotted : rule.Contains("dashed") ? BorderStyle.Dashed : BorderStyle.Single,
                FromText = true,
                Top = Math.Clamp(padding, 0, 31), Bottom = Math.Clamp(padding, 0, 31), Left = Math.Clamp(padding, 0, 31), Right = Math.Clamp(padding, 0, 31),
            };
        }

        /// <summary>A header or footer: its first paragraph's text, the parts a tab apart, ODF's fields as #Writer's.</summary>
        private PageFurniture FurnitureOf(XElement? furniture)
        {
            var paragraph = furniture?.Elements(Text + "p").FirstOrDefault(p => p.Value.Trim().Length > 0 || p.Descendants().Any()) ?? furniture?.Element(Text + "p");
            if (paragraph == null) return PageFurniture.Empty;
            var sb = new StringBuilder();
            void Walk(XElement e)
            {
                foreach (var node in e.Nodes())
                {
                    if (node is XText t) { sb.Append(Regex.Replace(t.Value, @"[ \t\r\n]+", " ")); continue; }
                    if (node is not XElement x) continue;
                    switch (x.Name.LocalName)
                    {
                        case "tab": sb.Append('\t'); break;
                        case "s": sb.Append(' ', int.TryParse(Attr(x, Text + "c"), out var c) ? Math.Clamp(c, 1, 100) : 1); break;
                        case "page-number": sb.Append(PageFields.Page); break;
                        case "page-count": sb.Append(PageFields.PageCount); break;
                        case "date": sb.Append(PageFields.Date); break;
                        case "time": sb.Append(PageFields.Time); break;
                        case "file-name" or "title": sb.Append(PageFields.DocumentName); break;
                        default: Walk(x); break;
                    }
                }
            }
            Walk(paragraph);
            var (character, format) = Resolve(Attr(paragraph, Text + "style-name"), _stylesAutomatic);
            var firstSpan = paragraph.Descendants(Text + "span").FirstOrDefault();
            if (firstSpan != null) character = ResolveText(character, Attr(firstSpan, Text + "style-name"), _stylesAutomatic);
            var parts = sb.ToString().Split('\t');
            var furnitureText = parts.Length >= 3 ? parts
                : format.Alignment == ParagraphAlignment.Center ? new[] { "", parts[0], parts.Length > 1 ? parts[1] : "" }
                : format.Alignment == ParagraphAlignment.Right ? new[] { "", "", string.Join(" ", parts) }
                : parts.Length == 2 ? new[] { parts[0], "", parts[1] } : new[] { parts[0], "", "" };
            return new PageFurniture { Left = furnitureText[0].Trim(), Center = furnitureText[1].Trim(), Right = string.Join(" ", furnitureText.Skip(2)).Trim(), Format = character };
        }

        /// <summary>Line numbering, the document's in ODF.</summary>
        private LineNumbering? LineNumbersOf()
        {
            var config = _stylesPart?.Root?.Element(Office + "styles")?.Element(Text + "linenumbering-configuration");
            if (config == null || Attr(config, Text + "number-lines") != "true") return null;
            return new LineNumbering
            {
                CountBy = int.TryParse(Attr(config, Text + "increment"), out var by) ? by : 1,
                Distance = Points(Attr(config, Text + "offset")) is { } offset && Math.Abs(offset - LineNumbering.AutoDistance) > 0.5 ? offset : 0,
                Restart = Attr(config, Text + "restart-on-page") == "true" ? LineNumberRestart.EachPage : LineNumberRestart.Continuous,
            }.Sanitized();
        }

        private DocumentProperties PropertiesOf()
        {
            var meta = Part("meta.xml")?.Root?.Element(Office + "meta");
            if (meta == null) return new DocumentProperties();
            DateTime? When(string? s) => DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var d) ? d : null;
            return new DocumentProperties
            {
                Title = meta.Element(Dc + "title")?.Value ?? "",
                Subject = meta.Element(Dc + "subject")?.Value ?? "",
                Description = meta.Element(Dc + "description")?.Value ?? "",
                Author = meta.Element(Meta + "initial-creator")?.Value ?? "",
                LastModifiedBy = meta.Element(Dc + "creator")?.Value ?? "",
                Keywords = string.Join(", ", meta.Elements(Meta + "keyword").Select(k => k.Value)),
                Created = When(meta.Element(Meta + "creation-date")?.Value),
                Modified = When(meta.Element(Dc + "date")?.Value),
            };
        }
    }
}
