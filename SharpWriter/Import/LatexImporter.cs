using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SharpWriter.Model;

namespace SharpWriter.Import;

/// <summary>
/// Reads a LaTeX document: the common subset a word processor can hold.
///
/// Structure comes in as styles (\section* to Heading 1, \maketitle to Title,
/// quote to Quote), lists as lists, tabular as tables (merged cells, shaded
/// header rows, tables in cells), maths as equations (inline, display, and the
/// equation and align environments), \includegraphics as pictures from beside
/// the .tex, and the geometry, columns, page numbering, headers and footers as
/// sections. Text formatting commands and declarations are applied.
///
/// What it cannot place it keeps as visible LaTeX — an unknown command and its
/// arguments, an unknown environment's \begin and \end — so nothing a document
/// says is silently lost. UI-free, so tested.
/// </summary>
public static class LatexImporter
{
    /// <summary>Reads a .tex file, finding its pictures beside it.</summary>
    public static TextDocument Load(string path) =>
        Read(File.ReadAllText(path), Path.GetDirectoryName(Path.GetFullPath(path)));

    /// <summary>Reads LaTeX source; <paramref name="directory"/> is where \includegraphics looks.</summary>
    public static TextDocument Read(string tex, string? directory = null)
    {
        var context = new Context(directory);
        var body = Preamble(tex, context);
        var reader = new Reader(body, context);
        var paragraphs = reader.ReadDocument();

        var document = new TextDocument(paragraphs)
        {
            Styles = context.Styles, FinalSection = reader.CurrentSection(), Adventure = context.Adventure, Properties = context.Properties,
        };
        Hyperlinks.ResolvePlaces(document);   // \hyperlink{name}: to the heading the name is
        return document;
    }

    /// <summary>Whether text is LaTeX: a \documentclass, or a \begin{document}.</summary>
    public static bool LooksLikeLatex(string text) =>
        text.Contains(@"\documentclass", StringComparison.Ordinal) || text.Contains(@"\begin{document}", StringComparison.Ordinal);

    // ---- what the whole read shares ---------------------------------------

    private sealed class Context
    {
        public Context(string? directory) => Directory = directory;

        public string? Directory { get; }
        public StyleSheet Styles { get; set; } = StyleSheet.CreateDefault();

        /// <summary>The adventure's system, from #Writer's \swadventure; null for an ordinary document.</summary>
        public AdventureSettings? Adventure;
        public int TableId;

        /// <summary>The document's properties, from hyperref's \hypersetup (and a non-empty \author).</summary>
        public DocumentProperties Properties = DocumentProperties.Empty;

        public double BaseSize = 12;
        public double ParagraphSkip = 6;
        public string Title = "", Author = "", Date = "";

        /// <summary>A table of contents' title (\contentsname) and depth (tocdepth), as set before \tableofcontents.</summary>
        public string ContentsTitle = "Contents";
        public int ContentsDepth = 3;
        public PageSetup Setup = PageSetup.Default;
        public PageFurniture Header = PageFurniture.Empty, Footer = PageFurniture.Empty;
        public PageNumberFormat Numbering = PageNumberFormat.Decimal;
    }

    /// <summary>
    /// The preamble's settings — class size, geometry, the body size #Writer
    /// writes, paragraph skip, title, headers and footers — and the body
    /// between \begin{document} and \end{document} (the whole text when there
    /// is no such thing: a fragment).
    /// </summary>
    private static string Preamble(string tex, Context context)
    {
        var begin = tex.IndexOf(@"\begin{document}", StringComparison.Ordinal);
        if (begin < 0) return tex;
        var end = tex.IndexOf(@"\end{document}", begin, StringComparison.Ordinal);
        var preamble = StripComments(tex[..begin]);
        var body = tex[(begin + @"\begin{document}".Length)..(end < 0 ? tex.Length : end)];

        // An adventure, as #Writer marks one: \providecommand{\swadventure}{dnd5e-srd5.2}. Its styles before anything reads one.
        if (System.Text.RegularExpressions.Regex.Match(preamble, @"\\providecommand\{\\swadventure\}\{([^}]*)\}") is { Success: true } adventure)
        {
            context.Adventure = new AdventureSettings { System = adventure.Groups[1].Value.Trim() };
            var system = context.Adventure.Definition;
            context.Styles = system.Styles(StyleSheet.CreateDefault(system.BodyFormat));
        }

        // \documentclass[11pt]{article}
        if (Command(preamble, "documentclass") is { } cls)
        {
            foreach (var option in cls.Optional.Split(','))
                if (option.Trim().EndsWith("pt") && double.TryParse(option.Trim()[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out var size))
                    context.BaseSize = size;
        }

        // \renewcommand{\normalsize}{\fontsize{14pt}{16.8pt}\selectfont}, as #Writer writes the body size.
        var normal = preamble.IndexOf(@"\renewcommand{\normalsize}", StringComparison.Ordinal);
        if (normal >= 0 && Command(preamble[normal..], "fontsize") is { } fontsize && Length(fontsize.Argument) is { } body12)
            context.BaseSize = body12;

        foreach (var geometry in Commands(preamble, "usepackage").Where(c => c.Argument == "geometry").Select(c => c.Optional)
                     .Concat(Commands(preamble, "geometry").Select(c => c.Argument)))
            context.Setup = Geometry(geometry, context.Setup);

        foreach (var setlength in Commands(preamble, "setlength"))
            if (setlength.Argument.Trim() == @"\parskip" && Length(setlength.Second) is { } skip)
                context.ParagraphSkip = skip;

        if (Command(preamble, "title") is { } title) context.Title = title.Argument;
        if (Command(preamble, "author") is { } author) context.Author = author.Argument;
        if (Command(preamble, "date") is { } date) context.Date = date.Argument;
        context.Properties = Properties(preamble);

        Furniture(preamble, context);
        return body;
    }

    /// <summary>
    /// The properties hyperref gives the PDF: \hypersetup{pdftitle={..},
    /// pdfauthor={..}, pdfsubject={..}, pdfkeywords={..}}, perhaps over
    /// several \hypersetups; the author from \author when it names one and
    /// hyperref does not.
    /// </summary>
    private static DocumentProperties Properties(string preamble)
    {
        var properties = DocumentProperties.Empty;
        foreach (var setup in Commands(preamble, "hypersetup"))
        {
            foreach (System.Text.RegularExpressions.Match key in System.Text.RegularExpressions.Regex.Matches(
                         setup.Argument, @"(\w+)\s*=\s*\{((?:[^{}]|\{[^{}]*\})*)\}"))
            {
                var value = PlainText(key.Groups[2].Value).Trim();
                properties = key.Groups[1].Value switch
                {
                    "pdftitle" => properties with { Title = value },
                    "pdfauthor" => properties with { Author = value },
                    "pdfsubject" => properties with { Subject = value },
                    "pdfkeywords" => properties with { Keywords = value },
                    _ => properties,
                };
            }
        }
        if (properties.Author.Length == 0 && Command(preamble, "author") is { } author && PlainText(author.Argument).Trim() is { Length: > 0 } name)
            properties = properties with { Author = name };
        return properties;
    }

    /// <summary>fancyhdr's \fancyhead and \fancyfoot, three slots each, with LaTeX's fields as #Writer's.</summary>
    private static void Furniture(string source, Context context)
    {
        foreach (var (name, header) in new[] { ("fancyhead", true), ("fancyfoot", false) })
        {
            foreach (var c in Commands(source, name))
            {
                var furniture = header ? context.Header : context.Footer;
                var text = Fields(c.Argument);
                var where = c.Optional.ToUpperInvariant();
                if (where.Length == 0 || where.Contains('C')) furniture = furniture with { Center = text };
                if (where.Contains('L')) furniture = furniture with { Left = text };
                if (where.Contains('R')) furniture = furniture with { Right = text };
                if (header) context.Header = furniture; else context.Footer = furniture;
            }
        }
    }

    /// <summary>A header's text: \thepage as {page}, the last page's number as {pages}, \today as {date}.</summary>
    private static string Fields(string latex)
    {
        // Held as markers while the LaTeX is made plain, which drops braces, then put in as #Writer's fields.
        const char page = '\u0001', pages = '\u0002', date = '\u0003';
        var s = latex.Replace(@"\thepage{}", page.ToString()).Replace(@"\thepage", page.ToString())
                     .Replace(@"\pageref*{LastPage}", pages.ToString()).Replace(@"\pageref{LastPage}", pages.ToString())
                     .Replace(@"\today{}", date.ToString()).Replace(@"\today", date.ToString());
        return PlainText(s).Replace(page.ToString(), PageFields.Page).Replace(pages.ToString(), PageFields.PageCount)
                           .Replace(date.ToString(), PageFields.Date);
    }

    /// <summary>LaTeX as plain text, for places that hold no formatting: escapes undone, commands' braces dropped.</summary>
    internal static string PlainText(string latex)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < latex.Length; i++)
        {
            var c = latex[i];
            if (c == '\\' && i + 1 < latex.Length)
            {
                var next = latex[i + 1];
                if (!char.IsLetter(next)) { sb.Append(next == '\\' ? ' ' : next); i++; continue; }
                var j = i + 1;
                while (j < latex.Length && char.IsLetter(latex[j])) j++;
                var name = latex[(i + 1)..j];
                sb.Append(name switch { "textbackslash" => "\\", "textasciitilde" => "~", "textasciicircum" => "^", "LaTeX" => "LaTeX", "TeX" => "TeX", _ => "" });
                i = j - 1;
                continue;
            }
            if (c is '{' or '}') continue;
            if (c == '~') { sb.Append('\u00A0'); continue; }
            sb.Append(c);
        }
        return sb.ToString().Trim();
    }

    private static PageSetup Geometry(string options, PageSetup setup)
    {
        foreach (var raw in options.Split(','))
        {
            var option = raw.Trim();
            var eq = option.IndexOf('=');
            var key = eq < 0 ? option : option[..eq].Trim();
            var value = eq < 0 ? "" : option[(eq + 1)..].Trim();
            var length = Length(value);
            switch (key)
            {
                case "letterpaper": setup = setup with { Paper = PaperSize.Letter }; break;
                case "legalpaper": setup = setup with { Paper = PaperSize.Legal }; break;
                case "a4paper": setup = setup with { Paper = PaperSize.A4 }; break;
                case "a5paper": setup = setup with { Paper = PaperSize.A5 }; break;
                case "executivepaper": setup = setup with { Paper = PaperSize.Executive }; break;
                case "landscape": setup = setup with { Orientation = PageOrientation.Landscape }; break;
                case "portrait": setup = setup with { Orientation = PageOrientation.Portrait }; break;
                case "margin" when length != null:
                    setup = setup with { MarginLeft = length.Value, MarginRight = length.Value, MarginTop = length.Value, MarginBottom = length.Value };
                    break;
                case "left" or "lmargin" or "inner" when length != null: setup = setup with { MarginLeft = length.Value }; break;
                case "right" or "rmargin" or "outer" when length != null: setup = setup with { MarginRight = length.Value }; break;
                case "top" or "tmargin" when length != null: setup = setup with { MarginTop = length.Value }; break;
                case "bottom" or "bmargin" when length != null: setup = setup with { MarginBottom = length.Value }; break;
                case "paperwidth" when length != null: setup = setup with { Paper = new PaperSize("Custom", length.Value, setup.Paper.Height) }; break;
                case "paperheight" when length != null: setup = setup with { Paper = new PaperSize("Custom", setup.Paper.Width, length.Value) }; break;
            }
        }
        return setup.Sanitized();
    }

    /// <summary>A TeX length in points: pt, bp, in, cm, mm, pc, em, ex; a share of \linewidth or \textwidth as of 6.5in.</summary>
    internal static double? Length(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim();
        foreach (var (unit, points) in new[] { ("\\linewidth", 468.0), ("\\textwidth", 468.0), ("\\columnwidth", 468.0), ("\\baselineskip", 14.4) })
        {
            if (!t.EndsWith(unit)) continue;
            var factor = t[..^unit.Length].Trim();
            return factor.Length == 0 ? points : double.TryParse(factor, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f * points : null;
        }
        var i = 0;
        while (i < t.Length && (char.IsDigit(t[i]) || t[i] is '.' or '-' or '+')) i++;
        if (i == 0 || !double.TryParse(t[..i], NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return null;
        return t[i..].Trim() switch
        {
            "pt" or "" => number,
            "bp" => number * 72.27 / 72,
            "in" => number * 72,
            "cm" => number * 72 / 2.54,
            "mm" => number * 72 / 25.4,
            "pc" => number * 12,
            "em" => number * 10,
            "ex" => number * 4.3,
            _ => null,
        };
    }

    // ---- finding commands in source ------------------------------------------

    internal sealed record Found(string Optional, string Argument, string Second);

    private static Found? Command(string source, string name) => Commands(source, name).FirstOrDefault();

    /// <summary>Each \name[optional]{argument}{second} in the source, arguments raw.</summary>
    private static IEnumerable<Found> Commands(string source, string name)
    {
        var needle = "\\" + name;
        var at = 0;
        while ((at = source.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
        {
            var i = at + needle.Length;
            at = i;
            if (i < source.Length && char.IsLetter(source[i])) continue;   // \titlefont is not \title
            var optional = "";
            i = SkipSpaces(source, i);
            if (i < source.Length && source[i] == '[') { optional = Balanced(source, ref i, '[', ']'); i = SkipSpaces(source, i); }
            var argument = "";
            if (i < source.Length && source[i] == '{') { argument = Balanced(source, ref i, '{', '}'); i = SkipSpaces(source, i); }
            var second = "";
            if (i < source.Length && source[i] == '{') second = Balanced(source, ref i, '{', '}');
            yield return new Found(optional, argument, second);
        }
    }

    private static int SkipSpaces(string s, int i)
    {
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        return i;
    }

    /// <summary>The text between an opening bracket at <paramref name="i"/> and its match, nesting and escapes respected; i ends after the match.</summary>
    private static string Balanced(string s, ref int i, char open, char close)
    {
        var depth = 0;
        var start = i + 1;
        for (; i < s.Length; i++)
        {
            var c = s[i];
            if (c == '\\') { i++; continue; }
            if (c == open || (open == '[' && c == '{')) depth++;
            else if (c == close || (open == '[' && c == '}')) depth--;
            if (depth == 0 && c == close)
            {
                var inner = s[start..i];
                i++;
                return inner;
            }
        }
        return s[start..];
    }

    /// <summary>Comments gone: % to the end of the line, unless escaped.</summary>
    private static string StripComments(string s)
    {
        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length) { sb.Append(s[i]).Append(s[i + 1]); i++; continue; }
            if (s[i] == '%')
            {
                while (i < s.Length && s[i] != '\n') i++;
                // A comment swallows its line end too, as TeX's does.
                while (i + 1 < s.Length && s[i + 1] is ' ' or '\t') i++;
                continue;
            }
            sb.Append(s[i]);
        }
        return sb.ToString();
    }

    // ---- the body ------------------------------------------------------------

    /// <summary>What a group carries: the character format, and paragraph settings declared in it.</summary>
    private sealed record State(
        CharacterFormat Format, ParagraphAlignment? Alignment, double IndentLeft, double IndentRight,
        double LineSpacing, bool Verbatim = false);

    private sealed class Reader
    {
        private readonly string _s;
        private readonly Context _context;
        private int _pos;

        private readonly List<Paragraph> _out = new();
        private List<Run> _runs = new();
        private readonly StringBuilder _text = new();
        private CharacterFormat? _textFormat;

        private State _state;
        private readonly Stack<State> _stack = new();

        // The paragraph being gathered: its style, list place, break and indent.
        private string _style = StyleSheet.NormalStyle;
        private readonly List<ListKind> _lists = new();
        private bool _listItem;
        private BreakKind _breakBefore = BreakKind.None;

        /// <summary>A \null before anything else: a page break after it leaves a blank first page.</summary>
        private bool _nullFirst;
        private double _firstLineIndent;
        private bool _forceParagraph;

        /// <summary>The paragraph's style was named by \swstyle, and ends with it.</summary>
        private bool _markedStyle;

        // The section being read: its page, columns, numbering, furniture.
        private PageSetup _setup;
        private PageFurniture _header, _footer;
        private PageNumberFormat _numbering;
        private int? _numberStart;
        private int _sectionStart;
        private double _columnSpacing = 36;
        private bool _lineBetween;

        public Reader(string source, Context context)
        {
            _s = StripComments(source.Replace("\r\n", "\n"));
            _context = context;
            _setup = context.Setup;
            _header = context.Header;
            _footer = context.Footer;
            _numbering = context.Numbering;

            _state = new State(BaseFormat(StyleSheet.NormalStyle), null, 0, 0, 1);
        }

        /// <summary>The body's text format for a style: the style's own, at the document's size where it is the body's.</summary>
        private CharacterFormat BaseFormat(string style)
        {
            var format = _context.Styles.Get(style).Character;
            return style == StyleSheet.NormalStyle || style == "Quote" ? format with { FontSize = _context.BaseSize } : format;
        }

        public SectionFormat CurrentSection() => new()
        {
            Setup = _setup,
            Header = _header,
            Footer = _footer,
            PageNumberFormat = _numbering,
            PageNumberStart = _numberStart,
        };

        public List<Paragraph> ReadDocument()
        {
            ReadUntil(() => false);
            EndParagraph();
            if (_out.Count == 0) _out.Add(new Paragraph(Array.Empty<Run>(), ParagraphFormatFor()));
            return _out;
        }

        /// <summary>Reads to the end, or until <paramref name="stop"/> says so (it is asked before each step).</summary>
        private void ReadUntil(Func<bool> stop)
        {
            while (_pos < _s.Length && !stop()) Step();
        }

        private bool AtEndOfGroup() => _pos < _s.Length && _s[_pos] == '}';

        private void Step()
        {
            var c = _s[_pos];
            switch (c)
            {
                case '\\':
                    ControlSequence();
                    return;
                case '{':
                    _pos++;
                    Group(_state);
                    return;
                case '}':
                    _pos++;   // a stray close: ignored
                    return;
                case '$':
                    Maths();
                    return;
                case '~':
                    _pos++;
                    Append("\u00A0");
                    return;
                case '\n':
                    // A blank line ends the paragraph; one line end is a space.
                    var blank = _pos + 1;
                    while (blank < _s.Length && _s[blank] is ' ' or '\t') blank++;
                    if (blank < _s.Length && _s[blank] == '\n')
                    {
                        EndParagraph();
                        _pos = blank + 1;
                        return;
                    }
                    _pos++;
                    Space();
                    return;
                case ' ' or '\t':
                    _pos++;
                    Space();
                    return;
                case '-':
                    if (_s.AsSpan(_pos).StartsWith("---")) { _pos += 3; Append("\u2014"); return; }
                    if (_s.AsSpan(_pos).StartsWith("--")) { _pos += 2; Append("\u2013"); return; }
                    break;
                case '`':
                    if (_s.AsSpan(_pos).StartsWith("``")) { _pos += 2; Append("\u201C"); return; }
                    _pos++; Append("\u2018"); return;
                case '\'':
                    if (_s.AsSpan(_pos).StartsWith("''")) { _pos += 2; Append("\u201D"); return; }
                    _pos++; Append("\u2019"); return;
            }
            _pos++;
            Append(c.ToString());
        }

        /// <summary>A brace group: its declarations end with it.</summary>
        private void Group(State state)
        {
            _stack.Push(_state);
            _state = state;
            ReadUntil(AtEndOfGroup);
            if (_pos < _s.Length) _pos++;   // the closing brace

            // A paragraph ended inside the group (\par) took the group's settings; text after it does not.
            _state = _stack.Pop();
        }

        /// <summary>Reads the next argument as a group with a changed format: \textbf{...}.</summary>
        private void FormattedArgument(Func<State, State> change)
        {
            SkipBlanks();
            if (_pos < _s.Length && _s[_pos] == '{')
            {
                _pos++;
                Group(change(_state));
            }
            else if (_pos < _s.Length)
            {
                // One token: \textbf x
                var saved = _state;
                _state = change(_state);
                Step();
                _state = saved;
            }
        }

        private void SkipBlanks()
        {
            while (_pos < _s.Length && _s[_pos] is ' ' or '\t' or '\n') _pos++;
        }

        /// <summary>A raw argument: {…} balanced, or a single token.</summary>
        private string RawArgument()
        {
            SkipBlanks();
            if (_pos >= _s.Length) return "";
            if (_s[_pos] == '{') return Balanced(_s, ref _pos, '{', '}');
            if (_s[_pos] == '\\')
            {
                var start = _pos++;
                while (_pos < _s.Length && char.IsLetter(_s[_pos])) _pos++;
                if (_pos == start + 1 && _pos < _s.Length) _pos++;
                return _s[start.._pos];
            }
            return _s[_pos++].ToString();
        }

        /// <summary>An address as hyperref takes one: as written, with \# \% \& \_ \~ for the characters themselves.</summary>
        private string UrlArgument()
        {
            var raw = RawArgument();
            if (raw.StartsWith('{') && raw.EndsWith('}')) raw = raw[1..^1];
            return System.Text.RegularExpressions.Regex.Replace(raw, @"\\([#%&_~{}$])", "$1").Trim();
        }

        private string OptionalArgument()
        {
            var save = _pos;
            SkipBlanks();
            if (_pos < _s.Length && _s[_pos] == '[') return Balanced(_s, ref _pos, '[', ']');
            _pos = save;
            return "";
        }

        // ---- text ------------------------------------------------------------

        private void Append(string text)
        {
            if (_state.Format != _textFormat) FlushText();
            _textFormat = _state.Format;
            _text.Append(text);
        }

        /// <summary>A space, unless the paragraph has nothing in it yet or already ends in one.</summary>
        private void Space()
        {
            if (_runs.Count == 0 && _text.Length == 0) return;
            if (_text.Length == 0 && _runs.All(r => r.Image is { IsFloating: true })) return;   // only a float's anchor so far
            if (_text.Length > 0 && _text[^1] is ' ' or '\u2028') return;
            if (_text.Length == 0 && _runs.Count > 0 && _runs[^1].Text.EndsWith(' ')) return;
            Append(" ");
        }

        private void FlushText()
        {
            if (_text.Length > 0 && _textFormat != null) _runs.Add(new Run(_text.ToString(), _textFormat));
            _text.Clear();
            _textFormat = null;
        }

        private void AddRun(Run run)
        {
            FlushText();
            _runs.Add(run);
        }

        private bool ParagraphHasContent => _runs.Count > 0 || _text.Length > 0;

        private ParagraphFormat ParagraphFormatFor()
        {
            var style = _context.Styles.Get(_style).Paragraph;
            var format = style with { StyleName = _style };
            if (_style == StyleSheet.NormalStyle) format = format with { SpaceAfter = _context.ParagraphSkip };
            if (_state.Alignment is { } alignment) format = format with { Alignment = alignment };
            if (_state.IndentLeft > 0) format = format with { IndentLeft = _state.IndentLeft };
            if (_state.IndentRight > 0) format = format with { IndentRight = _state.IndentRight };
            if (Math.Abs(_state.LineSpacing - 1) > 0.01) format = format with { LineSpacing = _state.LineSpacing };
            if (_firstLineIndent > 0) format = format with { FirstLineIndent = _firstLineIndent };
            if (_listItem && _lists.Count > 0) format = format with { List = _lists[^1], ListLevel = _lists.Count - 1 };
            if (_breakBefore != BreakKind.None) format = format with { BreakBefore = _breakBefore };
            return format;
        }

        /// <summary>Ends the paragraph being gathered, if it has anything in it (or was asked for, empty).</summary>
        private void EndParagraph()
        {
            FlushText();

            // Trailing spaces and line breaks are not content.
            while (_runs.Count > 0 && !_runs[^1].IsObject && _runs[^1].Text.Trim(' ', '\u2028').Length == 0) _runs.RemoveAt(_runs.Count - 1);
            if (_runs.Count > 0 && !_runs[^1].IsObject)
                _runs[^1] = _runs[^1].WithText(_runs[^1].Text.TrimEnd(' ', '\u2028'));

            if (_runs.Count > 0 || _forceParagraph)
            {
                _out.Add(new Paragraph(_runs, ParagraphFormatFor()));
                _breakBefore = BreakKind.None;
                _firstLineIndent = 0;
                _listItem = false;
            }
            _runs = new List<Run>();
            _forceParagraph = false;
            if (_style is "Title" || _style.StartsWith("Heading ", StringComparison.Ordinal)) _style = StyleSheet.NormalStyle;

            // A style named by #Writer's \swstyle lasts the one paragraph.
            if (_markedStyle) { _style = StyleSheet.NormalStyle; _markedStyle = false; }
        }

        /// <summary>A whole paragraph of its own: a heading, the title, a display equation.</summary>
        private void OwnParagraph(string style, Action content, ParagraphAlignment? alignment = null)
        {
            EndParagraph();
            var saved = _state;
            var savedStyle = _style;
            _style = style;
            // A styled paragraph (title, heading) has its style's alignment unless told otherwise.
            _state = _state with { Format = BaseFormat(style), Alignment = alignment ?? (style == StyleSheet.NormalStyle ? _state.Alignment : null) };
            content();
            EndParagraph();
            _state = saved;
            _style = savedStyle == style ? StyleSheet.NormalStyle : savedStyle;
        }

        // ---- maths ------------------------------------------------------------

        private void Maths()
        {
            if (_s.AsSpan(_pos).StartsWith("$$"))
            {
                _pos += 2;
                var end = _s.IndexOf("$$", _pos, StringComparison.Ordinal);
                if (end < 0) end = _s.Length;
                Display(_s[_pos..end]);
                _pos = Math.Min(_s.Length, end + 2);
                return;
            }

            _pos++;
            var close = _pos;
            while (close < _s.Length && !(_s[close] == '$' && _s[close - 1] != '\\')) close++;
            Inline(_s[_pos..close]);
            _pos = Math.Min(_s.Length, close + 1);
        }

        private void Inline(string latex) =>
            AddRun(Run.ForEquation(new EquationContent { Latex = CleanMaths(latex) }, _state.Format));

        /// <summary>A display equation: a centred paragraph of its own, as #Writer holds one.</summary>
        private void Display(string latex)
        {
            var equation = new EquationContent { Latex = CleanMaths(latex), Display = true };
            OwnParagraph(StyleSheet.NormalStyle, () => AddRun(Run.ForEquation(equation, _state.Format)), ParagraphAlignment.Center);
        }

        /// <summary>Maths without what is about numbering and cross-references, which an equation does not hold.</summary>
        private static string CleanMaths(string latex)
        {
            var s = latex;
            foreach (var command in new[] { "label", "tag" })
            {
                int at;
                while ((at = s.IndexOf("\\" + command + "{", StringComparison.Ordinal)) >= 0)
                {
                    var i = at + command.Length + 1;
                    Balanced(s, ref i, '{', '}');
                    s = s[..at] + s[i..];
                }
            }
            return s.Replace(@"\nonumber", "").Replace(@"\notag", "").Trim();
        }

        // ---- commands -----------------------------------------------------------

        private void ControlSequence()
        {
            var start = _pos;
            _pos++;   // the backslash
            if (_pos >= _s.Length) return;

            // A control symbol: \\, \%, \{, \[ ...
            if (!char.IsLetter(_s[_pos]))
            {
                var symbol = _s[_pos++];
                switch (symbol)
                {
                    case '\\':
                        OptionalArgument();   // \\[2pt]
                        if (_s.AsSpan(_pos).StartsWith("*")) _pos++;
                        Append("\u2028");
                        return;
                    case '[':
                    {
                        var end = _s.IndexOf(@"\]", _pos, StringComparison.Ordinal);
                        if (end < 0) end = _s.Length;
                        Display(_s[_pos..end]);
                        _pos = Math.Min(_s.Length, end + 2);
                        return;
                    }
                    case '(':
                    {
                        var end = _s.IndexOf(@"\)", _pos, StringComparison.Ordinal);
                        if (end < 0) end = _s.Length;
                        Inline(_s[_pos..end]);
                        _pos = Math.Min(_s.Length, end + 2);
                        return;
                    }
                    case ',' or ';' or ':' or ' ':
                        Append(" ");
                        return;
                    case '\'' or '`' or '^' or '"' or '~' or '=' or '.':
                        Accent(symbol);
                        return;
                    case '-':
                        Append("­");   // a discretionary hyphen: an optional hyphen (Phase 55)
                        return;
                    default:
                        Append(symbol.ToString());   // \% \& \# \$ \_ \{ \}
                        return;
                }
            }

            var nameStart = _pos;
            while (_pos < _s.Length && char.IsLetter(_s[_pos])) _pos++;
            var name = _s[nameStart.._pos];
            var starred = _pos < _s.Length && _s[_pos] == '*';
            if (starred) _pos++;

            // Spaces after a control word are its delimiter, not text.
            while (_pos < _s.Length && _s[_pos] is ' ' or '\t') _pos++;

            if (!Known(name, starred))
            {
                // Kept as it was written, arguments and all, so nothing is silently lost.
                var end = _pos;
                while (true)
                {
                    var probe = end;
                    while (probe < _s.Length && _s[probe] is ' ' or '\t') probe++;
                    if (probe < _s.Length && _s[probe] is '{' or '[')
                    {
                        Balanced(_s, ref probe, _s[probe], _s[probe] == '{' ? '}' : ']');
                        end = probe;
                        continue;
                    }
                    break;
                }
                Append(_s[start..end]);
                _pos = end;
            }
        }

        /// <summary>Does what a command means; false for one this reader does not know.</summary>
        private bool Known(string name, bool starred)
        {
            switch (name)
            {
                // Structure.
                case "section": Heading("Heading 1"); return true;
                case "subsection": Heading("Heading 2"); return true;
                case "subsubsection": Heading("Heading 3"); return true;
                case "paragraph": Heading("Heading 4"); return true;
                case "subparagraph": Heading("Heading 5"); return true;
                case "chapter": Heading("Heading 1"); return true;
                case "maketitle": MakeTitle(); return true;

                // #Writer's mark of a paragraph's style where LaTeX has no structure for it: an adventure's.
                case "swstyle":
                {
                    var style = RawArgument().Trim();
                    if (_context.Styles.Contains(style))
                    {
                        EndParagraph();
                        _style = style;
                        _markedStyle = true;
                    }
                    return true;
                }

                // A table of contents: #Writer's own, its entries made from the
                // headings. Lines added to it by hand are not kept.
                case "tableofcontents":
                    OwnParagraph(StyleSheet.NormalStyle, () => AddRun(Run.ForToc(
                        new TocContent { Title = _context.ContentsTitle, Levels = Math.Clamp(_context.ContentsDepth, 1, 3) },
                        BaseFormat(StyleSheet.NormalStyle))));
                    return true;
                case "addcontentsline":
                    RawArgument();
                    RawArgument();
                    RawArgument();
                    return true;
                case "title": _context.Title = RawArgument(); return true;
                case "author": _context.Author = RawArgument(); return true;
                case "date": _context.Date = RawArgument(); return true;

                // Character formatting, by argument.
                case "textbf": FormattedArgument(s => s with { Format = s.Format with { Bold = true } }); return true;
                case "textmd": FormattedArgument(s => s with { Format = s.Format with { Bold = false } }); return true;
                case "textup": FormattedArgument(s => s with { Format = s.Format with { Italic = false } }); return true;
                case "textit" or "emph" or "textsl": FormattedArgument(s => s with { Format = s.Format with { Italic = !s.Format.Italic || name != "emph" } }); return true;
                case "underline" or "uline": FormattedArgument(s => s with { Format = s.Format with { Underline = true } }); return true;
                case "sout" or "st": FormattedArgument(s => s with { Format = s.Format with { Strikethrough = true } }); return true;
                case "uuline": FormattedArgument(s => s with { Format = s.Format with { Underline = true, UnderlineStyle = UnderlineStyle.Double } }); return true;
                case "uwave": FormattedArgument(s => s with { Format = s.Format with { Underline = true, UnderlineStyle = UnderlineStyle.Wavy } }); return true;
                case "dotuline": FormattedArgument(s => s with { Format = s.Format with { Underline = true, UnderlineStyle = UnderlineStyle.Dotted } }); return true;
                case "dashuline": FormattedArgument(s => s with { Format = s.Format with { Underline = true, UnderlineStyle = UnderlineStyle.Dashed } }); return true;
                case "textsc": FormattedArgument(s => s with { Format = s.Format with { SmallCaps = true } }); return true;
                case "MakeUppercase": FormattedArgument(s => s with { Format = s.Format with { AllCaps = true } }); return true;
                case "textsuperscript": FormattedArgument(s => s with { Format = s.Format with { Position = VerticalPosition.Superscript } }); return true;
                case "textsubscript": FormattedArgument(s => s with { Format = s.Format with { Position = VerticalPosition.Subscript } }); return true;
                case "texttt": FormattedArgument(s => s with { Format = s.Format with { FontFamily = "Consolas" } }); return true;

                // Links, as hyperref writes them: \href{address}{text}, and \url{address} showing itself.
                case "href":
                {
                    var address = UrlArgument();
                    FormattedArgument(s => s with { Format = s.Format with { Link = address.Length > 0 ? address : null } });
                    return true;
                }
                case "pageref":
                {
                    // A heading's page: a cross-reference to it, by the \label's name, once all is read
                    // (one to no heading shows LaTeX's own ??).
                    var target = RawArgument().Trim('{', '}', ' ');
                    if (target.Length > 0) AddRun(Run.ForCrossRef(new CrossRefContent(target, CrossRefKind.Page, "??"), _state.Format));
                    return true;
                }
                case "hyperlink":
                {
                    // A place in the document, by hyperref's name; its heading is found once all is read.
                    var target = RawArgument().Trim('{', '}', ' ');
                    FormattedArgument(s => s with { Format = s.Format with { Link = target.Length > 0 ? Hyperlinks.ToHeading(target) : null } });
                    return true;
                }
                case "url":
                {
                    var address = UrlArgument();
                    var saved = _state;
                    _state = _state with { Format = _state.Format with { Link = address.Length > 0 ? address : null } };
                    Append(Hyperlinks.DisplayText(address));
                    _state = saved;
                    return true;
                }
                case "textrm" or "textnormal" or "textup" or "textmd" or "textsf" or "mbox" or "hbox" or "text":
                    FormattedArgument(s => s);
                    return true;
                case "textcolor":
                {
                    var model = OptionalArgument();
                    var colour = Colour(model, RawArgument());
                    FormattedArgument(s => colour == null ? s : s with { Format = s.Format with { Foreground = colour } });
                    return true;
                }
                case "colorbox" or "hl" or "highlight":
                {
                    var colour = name == "colorbox" ? Colour(OptionalArgument(), RawArgument()) : "#FFFF00";
                    FormattedArgument(s => colour == null ? s : s with { Format = s.Format with { Highlight = colour } });
                    return true;
                }
                case "fontsize":
                {
                    var size = Length(RawArgument());
                    RawArgument();   // the baseline skip
                    if (size is { } points) _state = _state with { Format = _state.Format with { FontSize = points } };
                    return true;
                }
                case "selectfont" or "normalfont" or "rmfamily" or "upshape" or "mdseries" or "sffamily" or "scshape":
                    return true;

                // Character formatting, by declaration: to the end of the group.
                case "bfseries" or "bf": _state = _state with { Format = _state.Format with { Bold = true } }; return true;
                case "itshape" or "it" or "em" or "slshape" or "sl": _state = _state with { Format = _state.Format with { Italic = true } }; return true;
                case "ttfamily" or "tt": _state = _state with { Format = _state.Format with { FontFamily = "Consolas" } }; return true;
                case "color":
                {
                    var colour = Colour(OptionalArgument(), RawArgument());
                    if (colour != null) _state = _state with { Format = _state.Format with { Foreground = colour } };
                    return true;
                }
                case "tiny" or "scriptsize" or "footnotesize" or "small" or "normalsize" or "large" or "Large" or "LARGE" or "huge" or "Huge":
                    _state = _state with { Format = _state.Format with { FontSize = RelativeSize(name) } };
                    return true;

                // Paragraph shape.
                case "par": EndParagraph(); return true;
                case "centering": _state = _state with { Alignment = ParagraphAlignment.Center }; return true;
                case "raggedright" or "RaggedRight" or "flushleft": _state = _state with { Alignment = ParagraphAlignment.Left }; return true;
                case "raggedleft" or "RaggedLeft": _state = _state with { Alignment = ParagraphAlignment.Right }; return true;
                case "justifying": _state = _state with { Alignment = ParagraphAlignment.Justify }; return true;
                case "noindent" or "indent" or "relax" or "protect" or "smallskip" or "medskip" or "bigskip" or "leavevmode":
                    return true;
                case "leftskip" or "rightskip":
                {
                    if (_pos < _s.Length && _s[_pos] == '=') _pos++;
                    var start = _pos;
                    while (_pos < _s.Length && (char.IsLetterOrDigit(_s[_pos]) || _s[_pos] is '.' or '-')) _pos++;
                    if (Length(_s[start.._pos]) is { } length)
                        _state = name == "leftskip" ? _state with { IndentLeft = length } : _state with { IndentRight = length };
                    return true;
                }
                case "setstretch":
                    if (double.TryParse(RawArgument(), NumberStyles.Float, CultureInfo.InvariantCulture, out var stretch))
                        _state = _state with { LineSpacing = stretch };
                    return true;
                case "hspace":
                {
                    var width = Length(RawArgument());
                    if (!ParagraphHasContent && width is > 0) _firstLineIndent = width.Value;
                    else Append(" ");
                    return true;
                }
                case "vspace":
                    RawArgument();
                    // #Writer writes an empty paragraph as a line's space.
                    if (!ParagraphHasContent) { _forceParagraph = true; EndParagraph(); }
                    return true;
                case "newline" or "linebreak": Append("\u2028"); return true;

                // Breaks.
                case "newpage" or "clearpage" or "pagebreak" or "cleardoublepage":
                    // With nothing before it LaTeX drops it — unless \null put something there.
                    if (_out.Count == 0 && _runs.Count == 0 && _text.Length == 0 && !_nullFirst) return true;
                    EndParagraph();
                    _breakBefore = BreakKind.Page;
                    return true;

                // #Writer's odd- and even-page section starts.
                case "swoddpage" or "swevenpage":
                    StartSection(_setup, start: name == "swoddpage" ? SectionStart.OddPage : SectionStart.EvenPage);
                    return true;

                case "null":
                    if (_out.Count == 0 && _runs.Count == 0 && _text.Length == 0) _nullFirst = true;
                    return true;
                case "columnbreak":
                    EndParagraph();
                    _breakBefore = BreakKind.Column;
                    return true;

                // Notes: a footnote is its argument's paragraphs, at the foot of the page; an endnote, at the end.
                case "footnote" or "endnote":
                {
                    OptionalArgument();   // \footnote[3]{...}: a number of its own, which #Writer does not keep
                    var kind = name == "footnote" ? NoteKind.Footnote : NoteKind.Endnote;
                    // In \footnotesize, as LaTeX sets a note.
                    var saved = _state;
                    _state = _state with { Format = _state.Format with { FontSize = RelativeSize("footnotesize") } };
                    var paragraphs = CellParagraphs(RawArgument());
                    _state = saved;
                    if (paragraphs.Count == 0) paragraphs.Add(new Paragraph(Array.Empty<Run>(), ParagraphFormat.Default));
                    var note = new NoteContent { Kind = kind, Paragraphs = paragraphs.Select(p => p.WithFormat(ParagraphFormat.Default)).ToList() };
                    AddRun(Run.ForNote(note, _state.Format));
                    return true;
                }
                case "theendnotes":
                    return true;   // where endnotes are printed: #Writer puts them at the end itself

                // Lists.
                case "item": Item(); return true;

                // Environments.
                case "begin": Begin(); return true;
                case "end": RawArgument(); return true;   // an \end met outside its environment's reading

                // Pictures.
                case "includegraphics": Picture(OptionalArgument(), RawArgument(), ImageWrap.None); return true;

                // Page setup in the body: a new section from here.
                case "newgeometry":
                {
                    var options = RawArgument();
                    StartSection(Geometry(options, _setup));
                    return true;
                }
                case "restoregeometry":
                    StartSection(_context.Setup);
                    return true;
                case "pagenumbering":
                    _numbering = RawArgument().Trim() switch
                    {
                        "roman" => PageNumberFormat.LowerRoman,
                        "Roman" => PageNumberFormat.UpperRoman,
                        "alph" => PageNumberFormat.LowerLetter,
                        "Alph" => PageNumberFormat.UpperLetter,
                        _ => PageNumberFormat.Decimal,
                    };
                    return true;
                case "setcounter":
                {
                    var counter = RawArgument().Trim();
                    var value = RawArgument().Trim();
                    if (counter == "page" && int.TryParse(value, out var page)) _numberStart = page;
                    if (counter == "tocdepth" && int.TryParse(value, out var depth)) _context.ContentsDepth = depth;
                    return true;
                }
                case "pagestyle" or "thispagestyle":
                    RawArgument();
                    return true;
                case "fancyhf":
                    RawArgument();
                    _header = PageFurniture.Empty;
                    _footer = PageFurniture.Empty;
                    return true;
                case "fancyhead" or "fancyfoot":
                {
                    var where = OptionalArgument().ToUpperInvariant();
                    var text = Fields(RawArgument());
                    var furniture = name == "fancyhead" ? _header : _footer;
                    if (where.Length == 0 || where.Contains('C')) furniture = furniture with { Center = text };
                    if (where.Contains('L')) furniture = furniture with { Left = text };
                    if (where.Contains('R')) furniture = furniture with { Right = text };
                    if (name == "fancyhead") _header = furniture; else _footer = furniture;
                    return true;
                }
                case "fancypagestyle":
                    RawArgument();
                    RawArgument();
                    return true;
                case "setlength" or "addtolength":
                {
                    // The gap and rule between columns, for the multicols that follows.
                    var what = RawArgument().Trim();
                    var length = Length(RawArgument());
                    if (what == @"\columnsep" && length is { } gap) _columnSpacing = gap;
                    if (what == @"\columnseprule" && length is { } rule) _lineBetween = rule > 0;
                    return true;
                }
                case "renewcommand" or "newcommand" or "providecommand":
                {
                    var command = RawArgument().Trim();
                    OptionalArgument();
                    var definition = RawArgument();
                    // The table of contents' title, its escapes undone.
                    if (command == @"\contentsname")
                        _context.ContentsTitle = System.Text.RegularExpressions.Regex.Replace(definition, @"\\([{}#$%&_])", "$1").Trim();
                    return true;
                }
                case "label" or "index" or "hypertarget" or "phantomsection" or "addcontentsline":
                    if (name != "phantomsection") RawArgument();
                    if (name == "addcontentsline") { RawArgument(); RawArgument(); }
                    return true;

                // Words LaTeX spells as commands.
                case "today": Append(DateTime.Today.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)); return true;
                case "LaTeX": Append("LaTeX"); return true;
                case "TeX": Append("TeX"); return true;
                case "ldots" or "dots" or "textellipsis": Append("\u2026"); return true;
                case "textbackslash": Append("\\"); return true;
                case "textasciitilde": Append("~"); return true;
                case "textasciicircum": Append("^"); return true;
                case "textendash": Append("\u2013"); return true;
                case "textemdash": Append("\u2014"); return true;
                case "textbullet": Append("\u2022"); return true;
                case "copyright" or "textcopyright": Append("\u00A9"); return true;
                case "textregistered": Append("\u00AE"); return true;
                case "texttrademark": Append("\u2122"); return true;
                case "euro" or "texteuro": Append("\u20AC"); return true;
                case "pounds" or "textsterling": Append("\u00A3"); return true;
                case "S": Append("\u00A7"); return true;
                case "P": Append("\u00B6"); return true;
                case "dag": Append("\u2020"); return true;
                case "ss": Append("\u00DF"); return true;
                case "o": Append("\u00F8"); return true;
                case "O": Append("\u00D8"); return true;
                case "aa": Append("\u00E5"); return true;
                case "AA": Append("\u00C5"); return true;
                case "ae": Append("\u00E6"); return true;
                case "AE": Append("\u00C6"); return true;
                case "oe": Append("\u0153"); return true;
                case "OE": Append("\u0152"); return true;
                case "l": Append("\u0142"); return true;
                case "L": Append("\u0141"); return true;
                case "quad" or "qquad": Append("\t"); return true;   // #Writer writes a tab as \quad
                case "enspace" or "thinspace": Append(" "); return true;
                case "c": Combine(RawArgument(), '\u0327'); return true;
                case "v": Combine(RawArgument(), '\u030C'); return true;
                case "u": Combine(RawArgument(), '\u0306'); return true;
                case "H": Combine(RawArgument(), '\u030B'); return true;
                case "k": Combine(RawArgument(), '\u0328'); return true;
            }
            return false;
        }

        private double RelativeSize(string name)
        {
            // LaTeX's own steps, relative to the body size (at 10pt: 5, 7, 8, 9, 10, 12, 14.4, 17.28, 20.74, 24.88).
            var factor = name switch
            {
                "tiny" => 0.5, "scriptsize" => 0.7, "footnotesize" => 0.8, "small" => 0.9, "normalsize" => 1,
                "large" => 1.2, "Large" => 1.44, "LARGE" => 1.728, "huge" => 2.074, "Huge" => 2.488, _ => 1,
            };
            return Math.Round(_context.BaseSize * factor * 2) / 2;
        }

        /// <summary>A colour: \textcolor[HTML]{C00000}, [RGB]{192,0,0}, [rgb]{.75,0,0}, or one of xcolor's names.</summary>
        private static string? Colour(string model, string value)
        {
            var v = value.Trim();
            switch (model.Trim())
            {
                case "HTML":
                    return v.Length == 6 ? "#" + v.ToUpperInvariant() : null;
                case "RGB":
                {
                    var parts = v.Split(',').Select(p => int.TryParse(p.Trim(), out var n) ? Math.Clamp(n, 0, 255) : -1).ToArray();
                    return parts.Length == 3 && parts.All(n => n >= 0) ? $"#{parts[0]:X2}{parts[1]:X2}{parts[2]:X2}" : null;
                }
                case "rgb":
                {
                    var parts = v.Split(',').Select(p => double.TryParse(p.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? (int)Math.Round(Math.Clamp(n, 0, 1) * 255) : -1).ToArray();
                    return parts.Length == 3 && parts.All(n => n >= 0) ? $"#{parts[0]:X2}{parts[1]:X2}{parts[2]:X2}" : null;
                }
            }
            return v.Split('!')[0] switch
            {
                "red" => "#FF0000", "green" => "#00FF00", "blue" => "#0000FF", "black" => "#000000", "white" => "#FFFFFF",
                "gray" or "grey" => "#808080", "darkgray" => "#404040", "lightgray" => "#BFBFBF", "yellow" => "#FFFF00",
                "cyan" => "#00FFFF", "magenta" => "#FF00FF", "orange" => "#FF8000", "purple" => "#BF0040", "brown" => "#BF8040",
                "teal" => "#008080", "olive" => "#808000", "violet" => "#800080", "lime" => "#BFFF00", "pink" => "#FFBFBF",
                _ => null,
            };
        }

        /// <summary>A text accent: \'e is é, \"o is ö — the letter with its combining mark, composed.</summary>
        private void Accent(char symbol)
        {
            var mark = symbol switch
            {
                '\'' => '\u0301', '`' => '\u0300', '^' => '\u0302', '"' => '\u0308', '~' => '\u0303', '=' => '\u0304', '.' => '\u0307', _ => '\0',
            };
            Combine(RawArgument(), mark);
        }

        private void Combine(string letter, char mark)
        {
            var l = letter.Trim();
            if (l is @"\i") l = "i";
            if (l is @"\j") l = "j";
            Append(l.Length == 0 ? mark.ToString() : (l + mark).Normalize(NormalizationForm.FormC));
        }

        private void Heading(string style)
        {
            OptionalArgument();   // a short title for the contents
            var title = RawArgument();
            OwnParagraph(style, () => Inner(title));
        }

        /// <summary>Reads a raw piece of source in place, as if it stood here.</summary>
        private void Inner(string source)
        {
            var reader = new Reader(source, _context) { _state = _state };
            reader._style = _style;
            reader._runs = _runs;
            reader.ReadUntil(() => false);
            reader.FlushText();
            _runs = reader._runs;
        }

        private void MakeTitle()
        {
            if (_context.Title.Length > 0) OwnParagraph("Title", () => Inner(_context.Title));
            foreach (var line in new[] { _context.Author, _context.Date })
                if (line.Trim().Length > 0)
                    OwnParagraph(StyleSheet.NormalStyle, () => Inner(line), ParagraphAlignment.Center);
        }

        private void Item()
        {
            EndParagraph();
            if (_lists.Count == 0) _lists.Add(ListKind.Bullet);   // \item outside a list
            _listItem = true;

            // \item[label]: the label in bold before the text, as description lists show it.
            var label = OptionalArgument();
            if (label.Length > 0)
            {
                var saved = _state;
                _state = _state with { Format = _state.Format with { Bold = true } };
                Inner(label);
                _state = saved;
                Append(" ");
            }
        }

        // ---- environments --------------------------------------------------------

        private void Begin()
        {
            var name = RawArgument().Trim();
            switch (name)
            {
                case "itemize" or "description":
                    List(ListKind.Bullet, name);
                    return;
                case "enumerate":
                    List(ListKind.Number, name);
                    return;
                case "center":
                    Environment(name, s => s with { Alignment = ParagraphAlignment.Center });
                    return;
                case "flushright":
                    Environment(name, s => s with { Alignment = ParagraphAlignment.Right });
                    return;
                case "flushleft":
                    Environment(name, s => s with { Alignment = ParagraphAlignment.Left });
                    return;
                // A stat block #Writer wrote: the creature whole is its argument; what shows it is passed over.
                case "swstatblock" or "swdccstat":
                {
                    var block = StatBlockContent.FromBase64(RawArgument());
                    EnvironmentSource(name);
                    if (block != null)
                        OwnParagraph(StyleSheet.NormalStyle, () => AddRun(Run.ForStatBlock(block, BaseFormat(StyleSheet.NormalStyle))));
                    return;
                }

                // A box #Writer wrote: its paragraphs' styles bring the box back.
                case "tcolorbox":
                    OptionalArgument();
                    Environment(name, s => s);
                    return;
                case "quote" or "quotation" or "verse":
                {
                    EndParagraph();
                    var saved = _style;
                    _style = "Quote";
                    var savedState = _state;
                    _state = _state with { Format = BaseFormat("Quote") };
                    ReadEnvironment(name);
                    EndParagraph();
                    _state = savedState;
                    _style = saved;
                    return;
                }
                case "abstract":
                    OwnParagraph("Heading 3", () => Append("Abstract"));
                    Environment(name, s => s);
                    return;
                case "verbatim" or "lstlisting" or "Verbatim" or "minted":
                    if (name is "lstlisting" or "Verbatim") OptionalArgument();
                    if (name == "minted") RawArgument();
                    Verbatim(name);
                    return;
                case "equation" or "equation*" or "displaymath" or "math":
                {
                    var latex = EnvironmentSource(name);
                    if (name == "math") Inline(latex); else Display(latex);
                    return;
                }
                case "align" or "align*" or "aligned" or "eqnarray" or "eqnarray*" or "flalign" or "flalign*" or "alignat" or "alignat*":
                {
                    if (name.StartsWith("alignat")) RawArgument();
                    var latex = EnvironmentSource(name).Replace("&=&", "&=");
                    Display(@"\begin{aligned} " + latex.Trim() + @" \end{aligned}");
                    return;
                }
                case "gather" or "gather*" or "multline" or "multline*":
                {
                    var latex = EnvironmentSource(name);
                    var lines = latex.Split(@"\\").Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
                    Display(lines.Count > 1 ? @"\begin{gathered} " + string.Join(@" \\ ", lines) + @" \end{gathered}" : latex);
                    return;
                }
                case "tabular" or "tabular*" or "tabularx" or "longtable" or "array":
                    if (name is "tabular*" or "tabularx") RawArgument();   // its width
                    OptionalArgument();                                      // its vertical position
                    Table(name, RawArgument());
                    return;
                case "table" or "table*" or "figure" or "figure*":
                    OptionalArgument();
                    Environment(name, s => s, captions: true);
                    return;
                case "wrapfigure":
                {
                    OptionalArgument();
                    var side = RawArgument().Trim();
                    OptionalArgument();
                    RawArgument();   // its width
                    var source = EnvironmentSource(name);
                    var graphic = source.IndexOf(@"\includegraphics", StringComparison.Ordinal);
                    if (graphic >= 0)
                    {
                        var i = graphic + @"\includegraphics".Length;
                        var options = "";
                        i = SkipSpaces(source, i);
                        if (i < source.Length && source[i] == '[') { options = Balanced(source, ref i, '[', ']'); i = SkipSpaces(source, i); }
                        var file = i < source.Length && source[i] == '{' ? Balanced(source, ref i, '{', '}') : "";
                        EndParagraph();
                        Picture(options, file, side.StartsWith("l", StringComparison.OrdinalIgnoreCase) || side.StartsWith("i") ? ImageWrap.Left : ImageWrap.Right);
                    }
                    return;
                }
                case "multicols" or "multicols*":
                {
                    var columns = int.TryParse(RawArgument().Trim(), out var n) ? Math.Clamp(n, 1, 4) : 2;
                    StartSection(_setup with { Columns = columns, ColumnSpacing = _columnSpacing, LineBetween = _lineBetween }, continuous: true);
                    ReadEnvironment(name);
                    StartSection(_setup with { Columns = 1 }, continuous: true);
                    return;
                }
                case "minipage":
                    OptionalArgument();
                    RawArgument();
                    Environment(name, s => s);
                    return;
                case "document":
                    return;
                default:
                    // Unknown: its content is read, its frame kept as visible LaTeX.
                    EndParagraph();
                    Append(@"\begin{" + name + "}");
                    EndParagraph();
                    ReadEnvironment(name);
                    EndParagraph();
                    Append(@"\end{" + name + "}");
                    EndParagraph();
                    return;
            }
        }

        private bool AtEnd(string name) => _s.AsSpan(_pos).StartsWith(@"\end{" + name + "}");

        /// <summary>Reads to the environment's \end, nested ones of the same name included, and past it.</summary>
        private void ReadEnvironment(string name)
        {
            ReadUntil(() => AtEnd(name));
            if (AtEnd(name)) _pos += (@"\end{" + name + "}").Length;
        }

        private void Environment(string name, Func<State, State> change, bool captions = false)
        {
            EndParagraph();
            var saved = _state;
            _state = change(_state);
            ReadEnvironment(name);
            EndParagraph();
            _state = saved;
        }

        /// <summary>An environment's source, unread, up to its matching \end.</summary>
        private string EnvironmentSource(string name)
        {
            var open = @"\begin{" + name + "}";
            var close = @"\end{" + name + "}";
            var depth = 1;
            var i = _pos;
            while (i < _s.Length)
            {
                if (_s.AsSpan(i).StartsWith(open)) { depth++; i += open.Length; continue; }
                if (_s.AsSpan(i).StartsWith(close))
                {
                    depth--;
                    if (depth == 0) break;
                    i += close.Length;
                    continue;
                }
                i++;
            }
            var source = _s[_pos..Math.Min(i, _s.Length)];
            _pos = Math.Min(_s.Length, i + close.Length);
            return source;
        }

        private void List(ListKind kind, string name)
        {
            EndParagraph();
            _lists.Add(kind);
            ReadEnvironment(name);
            EndParagraph();
            _lists.RemoveAt(_lists.Count - 1);
        }

        private void Verbatim(string name)
        {
            EndParagraph();
            var source = EnvironmentSource(name).Trim('\n');
            var format = BaseFormat(StyleSheet.NormalStyle) with { FontFamily = "Consolas" };
            foreach (var line in source.Split('\n'))
            {
                _out.Add(new Paragraph(line.Length == 0 ? Array.Empty<Run>() : new[] { new Run(line, format) },
                                       ParagraphFormatFor() with { SpaceAfter = 0 }));
            }
        }

        // ---- pictures --------------------------------------------------------------

        private void Picture(string options, string file, ImageWrap wrap)
        {
            var bytes = PictureBytes(file.Trim(), out var format);
            if (bytes == null)
            {
                // Not found: said so, visibly, rather than dropped.
                Append(@"\includegraphics{" + file.Trim() + "}");
                return;
            }

            var (pixelWidth, pixelHeight) = ImageHeader.Size(bytes);
            var width = (double?)null;
            var height = (double?)null;
            var scale = 1.0;
            foreach (var raw in options.Split(','))
            {
                var eq = raw.IndexOf('=');
                if (eq < 0) continue;
                var key = raw[..eq].Trim();
                var value = raw[(eq + 1)..].Trim();
                if (key == "width") width = Length(value);
                else if (key == "height") height = Length(value);
                else if (key == "scale" && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var s)) scale = s;
            }

            var ratio = pixelWidth > 0 && pixelHeight > 0 ? (double)pixelHeight / pixelWidth : 1;
            var natural = (Width: pixelWidth * 0.75 * scale, Height: pixelHeight * 0.75 * scale);   // 96 pixels to the inch
            var w = width ?? (height is { } h0 ? h0 / ratio : natural.Width);
            var h = height ?? (width is { } w0 ? w0 * ratio : natural.Height);

            AddRun(Run.ForImage(new ImageContent
            {
                Data = Convert.ToBase64String(bytes),
                Format = format,
                PixelWidth = Math.Max(1, pixelWidth),
                PixelHeight = Math.Max(1, pixelHeight),
                Width = Math.Max(1, w),
                Height = Math.Max(1, h),
                AltText = Path.GetFileNameWithoutExtension(file),
                Wrap = wrap,
            }, _state.Format));
        }

        private byte[]? PictureBytes(string file, out string format)
        {
            format = "png";
            if (_context.Directory == null || file.Length == 0) return null;
            var candidates = Path.HasExtension(file) ? new[] { file } : new[] { file + ".png", file + ".jpg", file + ".jpeg", file + ".gif", file + ".bmp" };
            foreach (var candidate in candidates)
            {
                var path = Path.Combine(_context.Directory, candidate.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(path)) continue;
                format = Path.GetExtension(path).TrimStart('.').ToLowerInvariant() switch { "jpg" => "jpeg", var e => e };
                if (format is not ("png" or "jpeg" or "gif" or "bmp")) return null;   // PDF and EPS figures are not pictures #Writer draws
                return File.ReadAllBytes(path);
            }
            return null;
        }

        // ---- sections ----------------------------------------------------------------

        /// <summary>Ends the section so far on the last paragraph read, and goes on in one with this page setup.</summary>
        private void StartSection(PageSetup setup, bool continuous = false, SectionStart? start = null)
        {
            EndParagraph();

            // A section with nothing in it yet just takes the new settings. An
            // odd- or even-page start ends one whatever the settings.
            if (_out.Count > _sectionStart && (setup != _setup || start != null))
            {
                var last = _out[^1];
                _out[^1] = last.WithFormat(last.Format with { SectionEnd = CurrentSection() with { Break = start ?? (continuous ? SectionStart.Continuous : SectionStart.NextPage) } });
                _numberStart = null;
                _sectionStart = _out.Count;
            }
            _setup = setup;
            if (!continuous) _breakBefore = BreakKind.None;
        }

        // ---- tables ------------------------------------------------------------------

        private sealed class Owner
        {
            public int Row, Column, RowSpan = 1, ColumnSpan = 1;
            public List<Paragraph> Paragraphs = new();
        }

        /// <summary>
        /// A tabular: rows split at \\, cells at &amp;, each cell's text read as
        /// paragraphs — a tabular in a cell becomes a table nested there —
        /// with \multicolumn and \multirow as merged cells, \rowcolor at the
        /// top as shaded header rows, and rules (| or \hline) as borders.
        /// </summary>
        private void Table(string name, string spec)
        {
            EndParagraph();
            var source = EnvironmentSource(name);
            var (columns, widths) = ColumnSpec(spec);
            var ruled = spec.Contains('|') || source.Contains(@"\hline");

            var rows = SplitTop(source, @"\\").Select(r => r.Trim()).ToList();
            // A last row that is only rules is not a row.
            while (rows.Count > 0 && Rules(rows[^1]).Length == 0) rows.RemoveAt(rows.Count - 1);

            var rowCount = Math.Max(1, rows.Count);
            var owners = new Owner?[rowCount, columns];
            var anchors = new List<Owner>();
            var shaded = new List<string?>();

            for (var r = 0; r < rows.Count; r++)
            {
                var row = Rules(rows[r]);
                string? shade = null;
                if (row.StartsWith(@"\rowcolor"))
                {
                    var i = @"\rowcolor".Length;
                    var model = "";
                    i = SkipSpaces(row, i);
                    if (i < row.Length && row[i] == '[') model = Balanced(row, ref i, '[', ']');
                    i = SkipSpaces(row, i);
                    var value = i < row.Length && row[i] == '{' ? Balanced(row, ref i, '{', '}') : "";
                    shade = Colour(model, value);
                    row = row[i..].Trim();
                }
                shaded.Add(shade);

                var column = 0;
                foreach (var rawCell in SplitTop(row, "&"))
                {
                    if (column >= columns) break;

                    // Under a \multirow from above, LaTeX still writes the cell, empty: it is the covered one.
                    if (owners[r, column] is { } covering)
                    {
                        column += covering.ColumnSpan;
                        continue;
                    }

                    var cell = rawCell.Trim();
                    var span = 1;
                    var rowSpan = 1;
                    if (cell.StartsWith(@"\multicolumn"))
                    {
                        var i = @"\multicolumn".Length;
                        i = SkipSpaces(cell, i);
                        span = int.TryParse(Balanced(cell, ref i, '{', '}').Trim(), out var n) ? n : 1;
                        i = SkipSpaces(cell, i);
                        Balanced(cell, ref i, '{', '}');
                        i = SkipSpaces(cell, i);
                        cell = i < cell.Length && cell[i] == '{' ? Balanced(cell, ref i, '{', '}') : cell[i..];
                        cell = cell.Trim();
                    }
                    if (cell.StartsWith(@"\multirow"))
                    {
                        var i = @"\multirow".Length;
                        i = SkipSpaces(cell, i);
                        if (i < cell.Length && cell[i] == '[') { Balanced(cell, ref i, '[', ']'); i = SkipSpaces(cell, i); }
                        rowSpan = int.TryParse(Balanced(cell, ref i, '{', '}').Trim(), out var n) ? n : 1;
                        i = SkipSpaces(cell, i);
                        Balanced(cell, ref i, '{', '}');
                        i = SkipSpaces(cell, i);
                        cell = i < cell.Length && cell[i] == '{' ? Balanced(cell, ref i, '{', '}') : cell[i..];
                    }
                    span = Math.Clamp(span, 1, columns - column);
                    rowSpan = Math.Clamp(rowSpan, 1, rowCount - r);

                    var owner = new Owner { Row = r, Column = column, RowSpan = rowSpan, ColumnSpan = span, Paragraphs = CellParagraphs(cell) };
                    anchors.Add(owner);
                    for (var rr = r; rr < r + rowSpan; rr++)
                        for (var c = column; c < column + span; c++)
                            owners[rr, c] = owner;
                    column += span;
                }

                for (var c = 0; c < columns; c++)
                {
                    if (owners[r, c] != null) continue;
                    var filler = new Owner { Row = r, Column = c };
                    owners[r, c] = filler;
                    anchors.Add(filler);
                }
            }

            var headerRows = shaded.TakeWhile(s => s != null).Count();
            var format = new TableFormat
            {
                Id = ++_context.TableId,
                RowCount = rowCount,
                ColumnCount = columns,
                ColumnWidths = widths.All(w => w > 0) && widths.Count == columns ? widths.Select(w => w + 12).ToList() : new List<double>(),
                BorderWidth = ruled ? 0.75 : 0,
                BorderColor = "#000000",
                HeaderRows = headerRows,
                HeaderShading = headerRows > 0 ? shaded[0]! : "",
            };

            var paragraphs = new List<Paragraph>();
            foreach (var owner in anchors.OrderBy(a => a.Row).ThenBy(a => a.Column))
            {
                var reference = new TableCellRef { Row = owner.Row, Column = owner.Column, RowSpan = owner.RowSpan, ColumnSpan = owner.ColumnSpan };
                var content = owner.Paragraphs.Count > 0 ? owner.Paragraphs : new List<Paragraph> { new(Array.Empty<Run>(), ParagraphFormat.Default) };
                var here = new TableLevel(format, reference);
                foreach (var paragraph in content)
                    paragraphs.Add(paragraph.WithFormat(paragraph.Format
                        .WithTableLevels(new[] { here }.Concat(paragraph.Format.TableLevels()).ToArray())));
            }

            if (_breakBefore != BreakKind.None && paragraphs.Count > 0)
            {
                paragraphs[0] = paragraphs[0].WithFormat(paragraphs[0].Format with { BreakBefore = _breakBefore });
                _breakBefore = BreakKind.None;
            }
            _out.AddRange(paragraphs);
        }

        /// <summary>A cell's paragraphs, read by a reader of its own on the same context.</summary>
        private List<Paragraph> CellParagraphs(string source)
        {
            var reader = new Reader(source.Replace(@"\par ", "\n\n").Replace(@"\par", "\n\n"), _context);
            reader._state = reader._state with { Format = _state.Format };
            reader.ReadUntil(() => false);
            reader.EndParagraph();
            return reader._out;
        }

        /// <summary>A row without its rules: \hline and \cline wherever they stand.</summary>
        private static string Rules(string row)
        {
            var s = row;
            foreach (var rule in new[] { @"\hline", @"\toprule", @"\midrule", @"\bottomrule" }) s = s.Replace(rule, "");
            int at;
            while ((at = s.IndexOf(@"\cline", StringComparison.Ordinal)) >= 0)
            {
                var i = SkipSpaces(s, at + @"\cline".Length);
                if (i < s.Length && s[i] == '{') Balanced(s, ref i, '{', '}');
                s = s[..at] + s[i..];
            }
            return s.Trim();
        }

        /// <summary>The columns a tabular's spec declares, and the widths of its p{}, m{} and b{} columns.</summary>
        private static (int Columns, List<double> Widths) ColumnSpec(string spec)
        {
            var widths = new List<double>();
            var expanded = Expand(spec);
            for (var i = 0; i < expanded.Length; i++)
            {
                var c = expanded[i];
                switch (c)
                {
                    case 'l' or 'c' or 'r' or 'X' or 'S':
                        widths.Add(0);
                        break;
                    case 'p' or 'm' or 'b':
                    {
                        i = SkipSpaces(expanded, i + 1);
                        var width = i < expanded.Length && expanded[i] == '{' ? Balanced(expanded, ref i, '{', '}') : "";
                        i--;
                        widths.Add(Length(width) ?? 0);
                        break;
                    }
                    case '@' or '!' or '>' or '<':
                    {
                        // @{...}, >{...}: no column of their own.
                        i = SkipSpaces(expanded, i + 1);
                        if (i < expanded.Length && expanded[i] == '{') Balanced(expanded, ref i, '{', '}');
                        i--;
                        break;
                    }
                }
            }
            return (Math.Max(1, widths.Count), widths);
        }

        /// <summary>*{3}{c|} written out: c|c|c|.</summary>
        private static string Expand(string spec)
        {
            var at = spec.IndexOf("*{", StringComparison.Ordinal);
            if (at < 0) return spec;
            var i = at + 1;
            var count = int.TryParse(Balanced(spec, ref i, '{', '}').Trim(), out var n) ? Math.Clamp(n, 0, 64) : 1;
            i = SkipSpaces(spec, i);
            var body = i < spec.Length && spec[i] == '{' ? Balanced(spec, ref i, '{', '}') : "";
            return Expand(spec[..at] + string.Concat(Enumerable.Repeat(body, count)) + spec[i..]);
        }

        /// <summary>
        /// Splits a table's source at \\ (rows) or &amp; (cells), but only where
        /// they stand outside braces and nested environments: a tabular in a
        /// cell, or a matrix in its maths, keeps its own.
        /// </summary>
        private static List<string> SplitTop(string source, string separator)
        {
            var rows = separator == @"\\";
            var parts = new List<string>();
            var depth = 0;
            var environments = 0;
            var start = 0;
            for (var i = 0; i < source.Length; i++)
            {
                var c = source[i];
                if (c == '\\')
                {
                    if (source.AsSpan(i).StartsWith(@"\begin{")) { environments++; i += 5; continue; }
                    if (source.AsSpan(i).StartsWith(@"\end{")) { environments--; i += 3; continue; }
                    if (rows && i + 1 < source.Length && source[i + 1] == '\\' && depth == 0 && environments == 0)
                    {
                        parts.Add(source[start..i]);
                        i++;
                        start = i + 1;
                        continue;
                    }
                    i++;   // an escaped character: \& is not a cell's end
                    continue;
                }
                if (c == '{') depth++;
                else if (c == '}') depth--;
                else if (!rows && c == '&' && depth == 0 && environments == 0)
                {
                    parts.Add(source[start..i]);
                    start = i + 1;
                }
            }
            parts.Add(source[start..]);
            return parts;
        }
    }
}

/// <summary>A picture's pixel size from its header: PNG, JPEG, GIF and BMP.</summary>
public static class ImageHeader
{
    public static (int Width, int Height) Size(byte[] b)
    {
        try
        {
            // PNG: IHDR's width and height, big-endian, at 16.
            if (b.Length > 24 && b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G')
                return (b[16] << 24 | b[17] << 16 | b[18] << 8 | b[19], b[20] << 24 | b[21] << 16 | b[22] << 8 | b[23]);

            // GIF: little-endian at 6.
            if (b.Length > 10 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F')
                return (b[6] | b[7] << 8, b[8] | b[9] << 8);

            // BMP: little-endian at 18.
            if (b.Length > 26 && b[0] == 'B' && b[1] == 'M')
                return (BitConverter.ToInt32(b, 18), Math.Abs(BitConverter.ToInt32(b, 22)));

            // JPEG: the first start-of-frame marker's height and width.
            if (b.Length > 4 && b[0] == 0xFF && b[1] == 0xD8)
            {
                var i = 2;
                while (i + 9 < b.Length)
                {
                    if (b[i] != 0xFF) { i++; continue; }
                    var marker = b[i + 1];
                    var length = b[i + 2] << 8 | b[i + 3];
                    if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                        return (b[i + 7] << 8 | b[i + 8], b[i + 5] << 8 | b[i + 6]);
                    i += 2 + length;
                }
            }
        }
        catch (ArgumentException)
        {
        }
        return (1, 1);
    }
}
