using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SharpWriter.Model;

namespace SharpWriter;

/// <summary>
/// A document as LaTeX: a complete, compilable .tex, written to be read and
/// edited by a person, with its pictures as files beside it.
///
/// Styles become structure — Heading 1 to 3 are \section* to \subsubsection*,
/// Title is \maketitle, Quote the quote environment — and lists, tables,
/// pictures, equations, page setup, columns, headers and footers become the
/// standard packages' commands. Direct formatting (bold, colour, sizes) is
/// written as such. UI-free, so tested; equations are already LaTeX.
/// </summary>
public static class LatexWriter
{
    /// <summary>Writes the .tex and each picture beside it, named after the .tex.</summary>
    public static void Export(TextDocument document, string path, string title = "")
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
        var stem = Path.GetFileNameWithoutExtension(path);
        var pictures = new List<(string Name, byte[] Bytes)>();

        string PictureFile(ImageContent image)
        {
            var extension = image.Format.ToLowerInvariant() switch { "jpeg" or "jpg" => "jpg", "png" => "png", _ => "png" };
            var name = $"{stem}-figure-{pictures.Count + 1}.{extension}";
            pictures.Add((name, image.ToBytes()));
            return name;
        }

        var tex = ToLatex(document, title, PictureFile);
        File.WriteAllText(path, tex, new UTF8Encoding(false));
        foreach (var (name, bytes) in pictures)
            File.WriteAllBytes(Path.Combine(directory, name), bytes);
    }

    /// <summary>The document as LaTeX; <paramref name="pictureFile"/> names (and keeps) each picture's file.</summary>
    public static string ToLatex(TextDocument document, string title, Func<ImageContent, string> pictureFile) =>
        new Writer(Revisions.Resolved(document), title, pictureFile).Write();   // the final text: changes accepted, no comments

    /// <summary>Text escaped for LaTeX: its ten special characters, tabs, and line breaks within a paragraph.</summary>
    public static string Escape(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            switch (c)
            {
                case '\\': sb.Append(@"\textbackslash{}"); break;
                case '{': sb.Append(@"\{"); break;
                case '}': sb.Append(@"\}"); break;
                case '#': sb.Append(@"\#"); break;
                case '$': sb.Append(@"\$"); break;
                case '%': sb.Append(@"\%"); break;
                case '&': sb.Append(@"\&"); break;
                case '_': sb.Append(@"\_"); break;
                case '~': sb.Append(@"\textasciitilde{}"); break;
                case '^': sb.Append(@"\textasciicircum{}"); break;
                case '\t': sb.Append(@"\quad "); break;
                case TextDocument.LineBreak: sb.Append("\\\\\n"); break;
                case '\u00A0': sb.Append('~'); break;
                case '\u00AD': sb.Append(@"\-"); break;              // an optional hyphen (Phase 55): TeX's own
                case '\u2011': sb.Append(@"\mbox{-}"); break;       // a hyphen no line ends at
                case Run.ObjectReplacement: break;
                default: sb.Append(c); break;
            }
        }
        return sb.ToString();
    }

    private sealed class Writer
    {
        private readonly TextDocument _document;
        private readonly string _title;
        private readonly Func<ImageContent, string> _pictureFile;
        private readonly StringBuilder _body = new();
        private readonly HashSet<string> _packages = new();
        private readonly double _baseSize;
        private readonly IReadOnlyList<SectionRegion> _sections;
        private readonly int _contentsDepth;

        // Each index mark's label, by its run, and by its offset for the index's entries: \label where it is, \pageref in the index.
        private readonly Dictionary<Run, int> _markLabels = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<int, int> _markLabelAt = new();
        private bool _indexMacros;

        // Lists open at the paragraph being written: their kinds, outermost first.
        private readonly List<ListKind> _lists = new();

        public Writer(TextDocument document, string title, Func<ImageContent, string> pictureFile)
        {
            _document = document;
            _title = title;
            _pictureFile = pictureFile;
            _sections = document.Sections();

            // How deep the deepest table of contents goes: the headings it lists need \addcontentsline.
            _contentsDepth = document.Paragraphs.SelectMany(p => p.Runs).Where(r => r.IsToc && r.Toc!.Caption == null).Select(r => r.Toc!.Levels).DefaultIfEmpty(0).Max();

            // Index marks numbered in order, when there is an index to list them.
            if (document.Paragraphs.Any(p => p.Runs.Any(r => r.IsIndex)))
            {
                var offset = 0;
                foreach (var p in document.Paragraphs)
                {
                    var at = offset;
                    foreach (var r in p.Runs)
                    {
                        if (r.IsIndexMark) { _markLabels[r] = _markLabels.Count + 1; _markLabelAt[at] = _markLabels.Count; }
                        at += r.Length;
                    }
                    offset += p.Length + 1;
                }
            }

            // The body text's size: the commonest size of ordinary paragraphs' text, by characters.
            _baseSize = document.Paragraphs
                .Where(p => p.Format.StyleName == StyleSheet.NormalStyle)
                .SelectMany(p => p.Runs).Where(r => !r.IsObject && r.Text.Length > 0)
                .GroupBy(r => Math.Round(r.Format.FontSize * 2) / 2)
                .OrderByDescending(g => g.Sum(r => r.Text.Length))
                .Select(g => g.Key).DefaultIfEmpty(12).First();

            // Headers and footers are fancyhdr's; a page count needs lastpage.
            if (_sections.Any(s => new[] { s.Header, s.Footer, s.EvenHeader, s.EvenFooter, s.FirstHeader, s.FirstFooter }.Any(f => !f.IsEmpty)))
            {
                _packages.Add("fancyhdr");
                var slots = _sections.SelectMany(s => new[] { s.Header, s.Footer, s.EvenHeader, s.EvenFooter, s.FirstHeader, s.FirstFooter }).SelectMany(f => new[] { f.Left, f.Center, f.Right });
                if (slots.Any(t => t.Contains(PageFields.PageCount))) _packages.Add("lastpage");
            }
        }

        public string Write()
        {
            var markers = _document.ListMarkers();
            var tables = _document.Tables();
            var paragraphs = _document.Paragraphs;

            for (var s = 0; s < _sections.Count; s++)
            {
                var section = _sections[s];
                if (s > 0) StartSection(section, _sections[s - 1]);
                if (section.Setup.Columns > 1) BeginColumns(section.Setup);

                for (var i = section.FirstParagraph; i <= section.LastParagraph; i++)
                {
                    var paragraph = paragraphs[i];

                    // A table is written whole, from its first paragraph.
                    if (paragraph.Format.InTable)
                    {
                        CloseLists();
                        var table = tables.FirstOrDefault(t => t.FirstParagraph == i);
                        if (table != null)
                        {
                            BreakBefore(paragraph.Format);
                            WriteTable(table, section.Setup.ContentWidth / Math.Max(1, section.Setup.Columns));
                            i = table.LastParagraph;
                        }
                        continue;
                    }

                    // Paragraphs sharing a box share one tcolorbox.
                    var box = paragraph.Format.Box;
                    if (box != null && (i == section.FirstParagraph || paragraphs[i - 1].Format is not { InTable: false } before || before.Box != box))
                        OpenBox(box);
                    WriteParagraph(paragraph, i == section.FirstParagraph && s == 0);
                    if (box != null && (i == section.LastParagraph || paragraphs[i + 1].Format is not { InTable: false } after || after.Box != box))
                        CloseBox();
                }

                CloseLists();
                if (section.Setup.Columns > 1) _body.AppendLine(@"\end{multicols}");
            }

            // Endnotes are printed where \theendnotes stands: after the text.
            var endnotes = _packages.Contains("endnotes") ? "\n" + @"\theendnotes" + "\n" : "";
            return Preamble() + @"\begin{document}" + "\n" + StartOfDocument() + _body + endnotes + "\n" + @"\end{document}" + "\n";
        }

        // ---- preamble ----------------------------------------------------

        private string Preamble()
        {
            // The title first: its formatting may need packages.
            var titleParagraph = TitleParagraph();
            var title = titleParagraph == null ? null : Runs(titleParagraph, keepSize: false);

            var first = _sections[0].Format;
            var sb = new StringBuilder();
            sb.AppendLine($"% Written by #Writer on {DateTime.Now:yyyy-MM-dd}. Compiles with pdfLaTeX, XeLaTeX or LuaLaTeX.");
            sb.AppendLine(@"\documentclass{article}");

            // Unicode text: XeLaTeX and LuaLaTeX take it through fontspec's OpenType
            // fonts; pdfLaTeX needs T1 encoding and textcomp for €, — and the like.
            sb.AppendLine(@"\usepackage{iftex}");
            sb.AppendLine(@"\ifPDFTeX");
            sb.AppendLine(@"  \usepackage[T1]{fontenc}");
            sb.AppendLine(@"  \usepackage{textcomp}");
            sb.AppendLine(@"\else");
            sb.AppendLine(@"  \usepackage{fontspec}");
            sb.AppendLine(@"\fi");
            sb.AppendLine(@"\usepackage[" + Geometry(first.Setup) + "]{geometry}");
            sb.AppendLine(@"\usepackage{amsmath,amssymb}");
            sb.AppendLine(@"\usepackage{anyfontsize}");
            sb.AppendLine(@"\usepackage{ragged2e}");
            foreach (var package in new[] { "graphicx", "wrapfig", "xcolor", "ulem", "multicol", "multirow", "array", "setspace", "fancyhdr", "lastpage", "endnotes", "tcolorbox", "refcount", "lettrine" })
            {
                if (!_packages.Contains(package)) continue;
                sb.AppendLine(package switch
                {
                    "xcolor" => _packages.Contains("colortbl") ? @"\usepackage[table]{xcolor}" : @"\usepackage{xcolor}",
                    "ulem" => @"\usepackage[normalem]{ulem}",
                    "tcolorbox" => @"\usepackage[breakable]{tcolorbox}",
                    _ => @"\usepackage{" + package + "}",
                });
            }

            // Boxes: square, padded as the editor pads them, breaking across columns and pages.
            if (_packages.Contains("tcolorbox"))
            {
                sb.AppendLine(@"\tcbset{swbox/.style={breakable, arc=0pt, outer arc=0pt, boxsep=0pt, left=" + Points(ParagraphBox.Inset) +
                              ", right=" + Points(ParagraphBox.Inset) + ", top=" + Points(ParagraphBox.Padding) + ", bottom=" + Points(ParagraphBox.Padding) +
                              ", before skip=6pt, after skip=6pt}}");
                foreach (var (hex, name) in _colours)
                    sb.AppendLine(@"\definecolor{" + name + "}{HTML}{" + Hex(hex) + "}");

                // A stat block's box; its argument is the creature for #Writer, which the box ignores.
                if (_statBlocks)
                    sb.AppendLine(@"\newtcolorbox{swstatblock}[1]{swbox, colback=" + Colour(StatLine.Background) + ", colframe=" + Colour(StatLine.Accent) +
                                  ", boxrule=0pt, toprule=3pt, bottomrule=3pt, left=8pt, right=8pt}");
            }

            // An adventure, and the styles LaTeX has no structure for, as #Writer reads them back; LaTeX ignores both.
            if (_document.Adventure is { } adventure) sb.AppendLine(@"\providecommand{\swadventure}{" + adventure.System + "}");
            if (_marksStyles) sb.AppendLine(@"\providecommand{\swstyle}[1]{}");
            if (_dccLines) sb.AppendLine(@"\newenvironment{swdccstat}[1]{\par\noindent}{\par}");

            // The document's own body size, and no first-line indent: #Writer
            // spaces paragraphs rather than indenting them.
            sb.AppendLine(@"\renewcommand{\normalsize}{\fontsize{" + Points(_baseSize) + "}{" + Points(_baseSize * 1.2) + @"}\selectfont}");
            sb.AppendLine(@"\setlength{\parindent}{0pt}");
            sb.AppendLine(@"\setlength{\parskip}{" + Points(ParagraphSkip()) + "}");

            if (_packages.Contains("fancyhdr")) sb.Append(Furniture(_sections[0]));

            // A watermark (Phase 53), as draftwatermark's: the first section's, on every page; words
            // corner to corner or across, in their colour, sized to the text area; or the picture.
            if (_sections[0].Format.Watermark is { } watermark)
            {
                sb.AppendLine(@"\usepackage{draftwatermark}");
                var (width, _) = watermark.BoxSize(_sections[0].Setup.ContentWidth, _sections[0].Setup.ContentHeight);
                if (watermark.Kind == WatermarkKind.Picture && watermark.Picture is { } picture)
                {
                    if (!_packages.Contains("graphicx")) sb.AppendLine(@"\usepackage{graphicx}");
                    sb.AppendLine(@"\SetWatermarkText{\includegraphics[width=" + Points(width) + "]{" + _pictureFile(picture) + "}}");
                    sb.AppendLine(@"\SetWatermarkAngle{0}");
                    sb.AppendLine(@"\SetWatermarkScale{1}");
                    if (watermark.Washout) sb.AppendLine(@"\SetWatermarkLightness{0.7}");
                }
                else
                {
                    var hex = watermark.Colour.TrimStart('#');
                    double Part(int at) => int.Parse(hex.Substring(at, 2), System.Globalization.NumberStyles.HexNumber) / 255.0;
                    sb.AppendLine(@"\SetWatermarkText{" + Escape(watermark.Text) + "}");
                    sb.AppendLine(@"\SetWatermarkAngle{" + (watermark.Diagonal ? "45" : "0") + "}");
                    sb.AppendLine(@"\SetWatermarkFontSize{" + Points(watermark.Size > 0 ? watermark.Size : 72) + "}");
                    sb.AppendLine(@"\SetWatermarkScale{" + (watermark.Size > 0 ? "1" : Points(width / Math.Max(1, watermark.Text.Length * 40)).Replace("pt", "")) + "}");
                    if (hex.Length == 6)
                        sb.AppendLine(@"\SetWatermarkColor[rgb]{" + string.Join(",", new[] { 0, 2, 4 }.Select(i => Points(Part(i)).Replace("pt", ""))) + "}");
                }
            }

            // A section starting on an odd or an even page: the next page of that
            // kind, with a blank page (no header or footer) between if need be.
            if (_parity)
            {
                sb.AppendLine(@"\newcommand{\swoddpage}{\clearpage\ifodd\value{page}\else\thispagestyle{empty}\null\clearpage\fi}");
                sb.AppendLine(@"\newcommand{\swevenpage}{\clearpage\ifodd\value{page}\thispagestyle{empty}\null\clearpage\fi}");
            }

            // An index's pages: each mark's \pageref, a page listed once however often it is marked, as Word lists them.
            if (_indexMacros)
            {
                sb.AppendLine(@"\newcommand*{\swidxlast}{}\newcommand*{\swidxsep}{}");
                sb.AppendLine(@"\newcommand*{\swidxentry}[1]{\gdef\swidxlast{}\gdef\swidxsep{#1}}");
                sb.AppendLine(@"\newcommand*{\swidxpage}[1]{\edef\swidxthis{\getpagerefnumber{#1}}\ifx\swidxthis\swidxlast\else\swidxsep\swidxthis\global\let\swidxlast\swidxthis\gdef\swidxsep{, }\fi}");
            }

            // Endnotes numbered i, ii, iii, as #Writer and Word number them.
            if (_packages.Contains("endnotes")) sb.AppendLine(@"\renewcommand{\theendnote}{\roman{endnote}}");

            // The document's properties, as the PDF's, and its links: hyperref (last, as
            // it asks to be). Links in Word's blue and not boxed; nothing else coloured.
            var info = PdfInfo(_document.Properties);
            if (info.Length > 0 || _links)
            {
                if (_links)
                {
                    sb.AppendLine(@"\usepackage{xcolor}");
                    sb.AppendLine(@"\definecolor{swlink}{HTML}{" + Hex(Hyperlinks.LinkColour) + "}");
                    sb.AppendLine(@"\usepackage[colorlinks,urlcolor=swlink,linkcolor=black,citecolor=black,filecolor=black]{hyperref}");
                }
                else sb.AppendLine(@"\usepackage[hidelinks]{hyperref}");
                if (info.Length > 0) sb.AppendLine(@"\hypersetup{" + info + "}");
            }

            if (title != null)
            {
                sb.AppendLine(@"\title{" + title + "}");
                sb.AppendLine(@"\author{}");
                sb.AppendLine(@"\date{}");
            }
            return sb.ToString();
        }

        /// <summary>hyperref's keys for the properties there are: pdftitle, pdfauthor, pdfsubject, pdfkeywords.</summary>
        private static string PdfInfo(DocumentProperties p)
        {
            var keys = new List<string>();
            void Key(string name, string value) { if (value.Length > 0) keys.Add(name + "={" + Escape(value.Replace('\n', ' ')) + "}"); }
            Key("pdftitle", p.Title);
            Key("pdfauthor", p.Author);
            Key("pdfsubject", p.Subject);
            Key("pdfkeywords", p.Keywords);
            return string.Join(", ", keys);
        }

        private string StartOfDocument()
        {
            var sb = new StringBuilder();
            sb.AppendLine(@"\normalsize");
            sb.AppendLine(@"\RaggedRight");
            sb.Append(PageNumbering(_sections[0].Format));
            if (TitleParagraph() != null) sb.AppendLine(@"\maketitle");
            if (_packages.Contains("fancyhdr")) sb.AppendLine(FirstPageStyle(_sections[0]));
            sb.AppendLine();
            return sb.ToString();
        }

        /// <summary>The first paragraph, when it is in the Title style: \maketitle's.</summary>
        private Paragraph? TitleParagraph() =>
            _document.Paragraphs.Count > 0 && _document.Paragraphs[0].Format.StyleName == "Title" && !_document.Paragraphs[0].Format.InTable
                ? _document.Paragraphs[0]
                : null;

        private double ParagraphSkip()
        {
            var normal = _document.Paragraphs.Where(p => p.Format.StyleName == StyleSheet.NormalStyle && !p.Format.IsList).ToList();
            return normal.Count == 0 ? 6 : normal.GroupBy(p => p.Format.SpaceAfter).OrderByDescending(g => g.Count()).First().Key;
        }

        private static string Geometry(PageSetup setup)
        {
            var paper = setup.Paper.Name switch
            {
                "Letter" => "letterpaper", "Legal" => "legalpaper", "A4" => "a4paper", "A5" => "a5paper",
                "Executive" => "executivepaper", _ => null,
            };
            var size = paper ?? $"paperwidth={Points(setup.Paper.Width)},paperheight={Points(setup.Paper.Height)}";
            var orientation = setup.Orientation == PageOrientation.Landscape ? ",landscape" : "";
            return $"{size}{orientation},left={Points(setup.MarginLeft)},right={Points(setup.MarginRight)}," +
                   $"top={Points(setup.MarginTop)},bottom={Points(setup.MarginBottom)}";
        }

        private static string Points(double points) => points.ToString("0.##", CultureInfo.InvariantCulture) + "pt";

        // ---- sections, columns, headers and footers ---------------------

        private void StartSection(SectionRegion section, SectionRegion previous)
        {
            CloseLists();
            var newPage = section.Start != SectionStart.Continuous || !SamePage(section.Setup, previous.Setup);

            // An odd- or even-page start: to the next page of that kind, a blank one first if need be.
            if (section.Start is SectionStart.OddPage or SectionStart.EvenPage)
            {
                _parity = true;
                _body.AppendLine(section.Start == SectionStart.OddPage ? @"\swoddpage" : @"\swevenpage");
            }
            if (!SamePage(section.Setup, previous.Setup))
            {
                // \newgeometry changes the margins from a new page; the paper's
                // size and orientation are fixed for the whole document in LaTeX.
                var s = section.Setup;
                if (s.Paper != previous.Setup.Paper || s.Orientation != previous.Setup.Orientation)
                    _body.AppendLine($"% This section is {s.Paper.Name}, {s.Orientation.ToString().ToLowerInvariant()}: LaTeX keeps one paper size for a document.");
                _body.AppendLine(@"\newgeometry{" + $"left={Points(s.MarginLeft)},right={Points(s.MarginRight)},top={Points(s.MarginTop)},bottom={Points(s.MarginBottom)}" + "}");
            }
            else if (newPage)
                _body.AppendLine(@"\newpage");

            if (_packages.Contains("fancyhdr") && (section.Header != previous.Header || section.Footer != previous.Footer))
                _body.Append(Furniture(section));
            _body.Append(PageNumbering(section.Format, previous.Format.PageNumberFormat));
            _body.AppendLine();
        }

        private static bool SamePage(PageSetup a, PageSetup b) =>
            a.Paper == b.Paper && a.Orientation == b.Orientation && a.MarginLeft == b.MarginLeft &&
            a.MarginRight == b.MarginRight && a.MarginTop == b.MarginTop && a.MarginBottom == b.MarginBottom;

        private void BeginColumns(PageSetup setup)
        {
            _packages.Add("multicol");
            _body.AppendLine(@"\setlength{\columnsep}{" + Points(setup.ColumnSpacing) + "}");
            _body.AppendLine(@"\setlength{\columnseprule}{" + (setup.LineBetween ? "0.4pt" : "0pt") + "}");
            _body.AppendLine(@"\begin{multicols}{" + setup.Columns + "}");
        }

        /// <summary>
        /// A section's numbering: its style where it changes (\pagenumbering,
        /// back to arabic too), and where it restarts. \pagenumbering itself
        /// starts again at 1, as LaTeX does it.
        /// </summary>
        private static string PageNumbering(SectionFormat format, PageNumberFormat previous = PageNumberFormat.Decimal)
        {
            var sb = new StringBuilder();
            if (format.PageNumberFormat != previous)
                sb.AppendLine(@"\pagenumbering{" + format.PageNumberFormat switch
                {
                    PageNumberFormat.LowerRoman => "roman",
                    PageNumberFormat.UpperRoman => "Roman",
                    PageNumberFormat.LowerLetter => "alph",
                    PageNumberFormat.UpperLetter => "Alph",
                    _ => "arabic",
                } + "}");
            if (format.PageNumberStart is { } start)
                sb.AppendLine(@"\setcounter{page}{" + start + "}");
            return sb.ToString();
        }

        /// <summary>A section's header and footer as fancyhdr's, the three slots each, fields as LaTeX's.</summary>
        private string Furniture(SectionRegion section)
        {
            var sb = new StringBuilder();
            sb.AppendLine(@"\pagestyle{fancy}");
            sb.AppendLine(@"\fancyhf{}");
            sb.AppendLine(@"\renewcommand{\headrulewidth}{0pt}");
            // Odd and even pages (Phase 47): each slot the odd page's or the even page's by the page's number.
            Slots(sb, @"\fancyhead", section.Header, section.Format.OddEven ? section.EvenHeader : null);
            Slots(sb, @"\fancyfoot", section.Footer, section.Format.OddEven ? section.EvenFooter : null);
            return sb.ToString();
        }

        private static void Slots(StringBuilder sb, string command, PageFurniture furniture, PageFurniture? even = null)
        {
            var slots = new[] { ("L", furniture.Left, even?.Left), ("C", furniture.Center, even?.Center), ("R", furniture.Right, even?.Right) };
            foreach (var (position, text, evenText) in slots)
            {
                if (even == null) { if (!string.IsNullOrEmpty(text)) sb.AppendLine($"{command}[{position}]{{{Fields(text)}}}"); continue; }
                if (string.IsNullOrEmpty(text) && string.IsNullOrEmpty(evenText)) continue;
                sb.AppendLine($@"{command}[{position}]{{\ifodd\value{{page}}{Fields(text)}\else {Fields(evenText ?? "")}\fi}}");
            }
        }

        /// <summary>A first page with its own header and footer (Phase 47), or without them, where the section says so.</summary>
        private string FirstPageStyle(SectionRegion section)
        {
            if (!section.HeaderFirstDiffers && !section.FooterFirstDiffers) return "";
            var sb = new StringBuilder(@"\fancypagestyle{firstpage}{\fancyhf{}\renewcommand{\headrulewidth}{0pt}");
            var inner = new StringBuilder();
            if (section.Format.DifferentFirst)
            {
                Slots(inner, @"\fancyhead", section.FirstHeader);
                Slots(inner, @"\fancyfoot", section.FirstFooter);
            }
            else
            {
                if (!section.HeaderFirstDiffers) Slots(inner, @"\fancyhead", section.Header);
                if (!section.FooterFirstDiffers) Slots(inner, @"\fancyfoot", section.Footer);
            }
            sb.Append(inner.ToString().Replace("\n", "")).Append('}');
            sb.Append('\n').Append(@"\thispagestyle{firstpage}");
            return sb.ToString();
        }

        /// <summary>Header text with its fields: {page} is \thepage, {pages} the last page's number, {date} \today.</summary>
        private static string Fields(string template)
        {
            var sb = new StringBuilder();
            var rest = template;
            while (rest.Length > 0)
            {
                var (token, at) = new[] { PageFields.Page, PageFields.PageCount, PageFields.Date }
                    .Select(t => (t, rest.IndexOf(t, StringComparison.Ordinal))).Where(x => x.Item2 >= 0)
                    .OrderBy(x => x.Item2).Select(x => (x.t, x.Item2)).DefaultIfEmpty((null!, -1)).First();
                if (at < 0) { sb.Append(Escape(rest)); break; }
                sb.Append(Escape(rest[..at]));
                sb.Append(token == PageFields.Page ? @"\thepage{}" : token == PageFields.PageCount ? @"\pageref{LastPage}" : @"\today{}");
                rest = rest[(at + token.Length)..];
            }
            return sb.ToString();
        }

        // ---- paragraphs --------------------------------------------------

        /// <summary>Whether an odd- or even-page start was written, so its commands are defined.</summary>
        private bool _parity;

        private void BreakBefore(ParagraphFormat format)
        {
            // Before anything at all, a page break leaves a blank first page, as
            // in #Writer and Word; LaTeX drops a \newpage with nothing before it.
            if (format.BreakBefore == BreakKind.Page && _body.ToString().Trim().Length == 0) _body.AppendLine(@"\null\newpage");
            else if (format.BreakBefore == BreakKind.Page) _body.AppendLine(@"\newpage");
            else if (format.BreakBefore == BreakKind.Column) _body.AppendLine(@"\columnbreak");
        }

        /// <summary>
        /// A drop cap (Phase 48) as lettrine's: <c>\lettrine[lines=3]{O}{}</c>, in
        /// the margin with lhang=1; <paramref name="rest"/> the paragraph after
        /// its letter. Nothing, and the paragraph itself, without one.
        /// </summary>
        private string Lettrine(Paragraph paragraph, out Paragraph rest)
        {
            rest = paragraph;
            if (paragraph.Format.DropCap is not { } drop || paragraph.Runs.Count == 0 || paragraph.Runs[0] is not { IsObject: false, Length: > 0 } first ||
                char.IsWhiteSpace(first.Text[0]))
                return "";
            _packages.Add("lettrine");
            var runs = (first.Length > 1 ? new[] { first.Slice(1, first.Length - 1) } : Array.Empty<Run>()).Concat(paragraph.Runs.Skip(1)).ToList();
            rest = new Paragraph(runs, paragraph.Format);
            var options = $"lines={Math.Clamp(drop.Lines, 1, DropCap.MaximumLines)}" + (drop.Kind == DropCapKind.InMargin ? ",lhang=1" : "") +
                          (drop.Distance > 0 ? $",findent={Points(drop.Distance)}" : "");
            return @"\lettrine[" + options + "]{" + Escape(first.Text[..1]) + "}{}";
        }

        /// <summary>Each list paragraph's marker as #Writer shows it, by the paragraph.</summary>
        private Dictionary<Paragraph, string>? _markerOf;

        private string MarkerOf(Paragraph paragraph)
        {
            if (_markerOf == null)
            {
                var markers = _document.ListMarkers();
                _markerOf = new Dictionary<Paragraph, string>(ReferenceEqualityComparer.Instance);
                for (var i = 0; i < _document.Paragraphs.Count; i++) _markerOf[_document.Paragraphs[i]] = markers[i];
            }
            return _markerOf.TryGetValue(paragraph, out var marker) ? marker : "";
        }

        private void WriteParagraph(Paragraph paragraph, bool first)
        {
            var pf = paragraph.Format;

            // The title is \maketitle's, written in the preamble.
            if (first && pf.StyleName == "Title") return;

            if (!pf.IsList || pf.ListFromStyle) CloseLists();   // a numbered heading is a heading
            BreakBefore(pf);

            // A heading a link goes to: hyperref's target, just before it.
            // And a \label after it, for a cross-reference's \pageref.
            var target = DocumentOutline.LevelOf(_document, paragraph) > 0 && Targets.Contains(Hyperlinks.Slug(DocumentOutline.Display(paragraph)))
                ? TargetName(DocumentOutline.Display(paragraph)) : null;
            if (target != null) _body.AppendLine(@"\hypertarget{" + target + "}{}");

            // A display equation alone in its paragraph is LaTeX's display maths.
            if (paragraph.Runs is [{ Equation: { Display: true } display }])
            {
                CloseLists();
                _body.Append(@"\[ ").Append(display.Latex).AppendLine(@" \]");
                return;
            }

            // Floated pictures go before the paragraph they are anchored in, as wrapfig wants.
            foreach (var floated in paragraph.Runs.Select(r => r.Image).Where(i => i is { IsFloating: true, Data.Length: > 0 }))
            {
                _packages.Add("graphicx");
                _packages.Add("wrapfig");
                var side = floated!.Wrap == ImageWrap.Left ? "l" : "r";
                _body.AppendLine($@"\begin{{wrapfigure}}{{{side}}}{{{Points(floated.Width + 6)}}}");
                _body.AppendLine($@"\includegraphics[width={Points(floated.Width)},height={Points(floated.Height)}]{{{_pictureFile(floated)}}}");
                _body.AppendLine(@"\end{wrapfigure}");
            }

            // The built-in headings, 1 to 9, as LaTeX's sectioning; any other style (an adventure's Area, one of the
            // user's own) is a paragraph marked with its name, \swstyle, which reads back as it was.
            var heading = (pf.StyleName == "Title" || !StyleSheet.IsBuiltIn(pf.StyleName) ? 0 : DocumentOutline.LevelOf(_document, paragraph)) switch
            {
                1 => @"\section*",
                2 => @"\subsection*",
                3 => @"\subsubsection*",
                4 => @"\paragraph*",
                >= 5 => @"\subparagraph*",
                _ => null,
            };
            if (heading != null)
            {
                var number = pf.IsList && pf.ListFromStyle && MarkerOf(paragraph) is { Length: > 0 } shown ? Escape(shown) + @"\quad " : "";   // a numbered heading's number
                _body.AppendLine(heading + "{" + number + Runs(paragraph, keepSize: false) + "}");
                if (target != null) _body.AppendLine(@"\label{" + target + "}");

                // A starred heading is not listed by itself: a table of contents
                // is told of it, down to the depth it goes.
                var level = DocumentOutline.LevelOf(_document, paragraph);
                if (level > 0 && level <= _contentsDepth)
                    _body.AppendLine(@"\addcontentsline{toc}{" + heading[1..^1] + "}{" + Escape(DocumentOutline.Display(paragraph)) + "}");
                return;
            }

            if (target != null) _body.AppendLine(@"\label{" + target + "}");

            // A stat block: set in its box, the creature whole as the environment's argument for #Writer to read back.
            if (paragraph.Runs.FirstOrDefault(r => r.IsStatBlock)?.StatBlock is { } statBlock)
            {
                CloseLists();
                WriteStatBlock(statBlock);
                return;
            }

            // A table of figures: LaTeX's \listoffigures lists only floats' captions, so its entries are written as they stand.
            if (paragraph.Runs.FirstOrDefault(r => r.IsToc)?.Toc is { Caption: { } label } figures)
            {
                CloseLists();
                _body.AppendLine(@"\noindent\textbf{" + Escape(figures.Title) + "}");
                _body.AppendLine();
                foreach (var (_, entry) in Captions.Of(_document.Paragraphs, label))
                    _body.AppendLine(@"\noindent " + Escape(entry) + @"\par");
                _body.AppendLine();
                return;
            }

            // A bibliography (Phase 58): an entry a paragraph, with Word's half-inch hanging indent, its titles in italics.
            if (paragraph.Runs.Any(r => r.IsBibliography))
            {
                CloseLists();
                foreach (var entry in Citations.Entries(_document))
                    _body.AppendLine(@"\noindent\hangindent=0.5in " + string.Concat(entry.Select(part => part.Italic ? @"\textit{" + Escape(part.Text) + "}" : Escape(part.Text).Replace("\t", @"\quad "))) + @"\par");
                _body.AppendLine();
                return;
            }

            // An index: its entries written as #Writer builds them, each mark's page a \pageref, in columns.
            if (paragraph.Runs.FirstOrDefault(r => r.IsIndex)?.Index is { } index)
            {
                CloseLists();
                WriteIndex(index);
                return;
            }

            // A table of contents is LaTeX's own, under its title, as deep as it goes.
            if (paragraph.Runs.FirstOrDefault(r => r.IsToc)?.Toc is { } toc)
            {
                CloseLists();
                _body.AppendLine(@"\renewcommand{\contentsname}{" + Escape(toc.Title) + "}");
                _body.AppendLine(@"\setcounter{tocdepth}{" + toc.Levels + "}");
                _body.AppendLine(@"\tableofcontents");
                _body.AppendLine();
                return;
            }

            if (pf.IsList)
            {
                OpenLists(pf);
                // An item of a definition (Phase 46): its marker exactly, as #Writer shows it; a plain item, LaTeX's own.
                var itemLabel = pf.ListId != null && MarkerOf(paragraph) is { Length: > 0 } marker ? "[" + Escape(marker) + "]" : "";
                _body.AppendLine(@"\item" + itemLabel + " " + StyleMark(pf) + Runs(paragraph));
                return;
            }

            var text = paragraph.Length == 0 ? "" : StyleMark(pf) + Lettrine(paragraph, out var rest) + Runs(rest);
            if (paragraph.Length == 0)
            {
                // An empty paragraph is a blank line's space.
                _body.AppendLine(@"\vspace{\baselineskip}");
                _body.AppendLine();
                return;
            }

            if (pf.StyleName == "Quote")
            {
                _body.AppendLine(@"\begin{quote}");
                _body.AppendLine(text);
                _body.AppendLine(@"\end{quote}");
                return;
            }

            // Alignment, indents and spacing that differ from the plain paragraph are set for this one, in a group.
            var setup = new StringBuilder();
            switch (pf.Alignment)
            {
                case ParagraphAlignment.Center: setup.Append(@"\centering"); break;
                case ParagraphAlignment.Right: setup.Append(@"\RaggedLeft"); break;
                case ParagraphAlignment.Justify: setup.Append(@"\justifying"); break;
            }
            if (pf.IndentLeft > 0) setup.Append(@"\leftskip=" + Points(pf.IndentLeft) + " ");
            if (pf.IndentRight > 0) setup.Append(@"\rightskip=" + Points(pf.IndentRight) + " ");
            if (Math.Abs(pf.LineSpacing - 1) > 0.01)
            {
                _packages.Add("setspace");
                setup.Append(@"\setstretch{" + pf.LineSpacing.ToString("0.##", CultureInfo.InvariantCulture) + "}");
            }
            var indent = pf.FirstLineIndent > 0 ? @"\hspace*{" + Points(pf.FirstLineIndent) + "}" : "";

            if (setup.Length == 0) _body.AppendLine(indent + text);
            else _body.AppendLine("{" + setup + " " + indent + text + @"\par}");
            _body.AppendLine();
        }

        // ---- boxes and adventure styles -----------------------------------

        /// <summary>The colours boxes use, by #RRGGBB, each defined once in the preamble under its name.</summary>
        private readonly Dictionary<string, string> _colours = new(StringComparer.OrdinalIgnoreCase);

        private string Colour(string hex)
        {
            if (!_colours.TryGetValue(hex, out var name)) _colours[hex] = name = "swcolour" + (char)('a' + _colours.Count % 26) + (_colours.Count / 26 > 0 ? (_colours.Count / 26).ToString(CultureInfo.InvariantCulture) : "");
            return name;
        }

        /// <summary>A box as tcolorbox draws it: square, its padding, its shading, and the rules it has, breaking across columns and pages.</summary>
        private void OpenBox(ParagraphBox box)
        {
            CloseLists();
            _packages.Add("tcolorbox");
            var rule = Points(box.HasBorder ? box.BorderWidth : 0);
            var rules = !box.HasBorder ? "boxrule=0pt"
                : box.Edges == BoxEdges.All ? "boxrule=" + rule
                : "boxrule=0pt" + (box.Has(BoxEdges.Top) ? ", toprule=" + rule : "") + (box.Has(BoxEdges.Left) ? ", leftrule=" + rule : "")
                  + (box.Has(BoxEdges.Bottom) ? ", bottomrule=" + rule : "") + (box.Has(BoxEdges.Right) ? ", rightrule=" + rule : "");
            var back = box.Fill.Length > 0 ? Colour(box.Fill) : "white";
            var frame = box.HasBorder ? Colour(box.Border) : back;
            _body.AppendLine(@"\begin{tcolorbox}[swbox, colback=" + back + ", colframe=" + frame + ", " + rules + "]");
        }

        private void CloseBox()
        {
            CloseLists();
            _body.AppendLine(@"\end{tcolorbox}");
            _body.AppendLine();
        }

        private bool _statBlocks;
        private bool _dccLines;

        /// <summary>
        /// An index, as the editor sets it: an entry a paragraph, a subentry
        /// indented, wrapped lines hanging; its pages each mark's \pageref, after
        /// a comma or, right-aligned, after dot leaders; in columns with multicol.
        /// </summary>
        private void WriteIndex(IndexContent index)
        {
            var lines = Indexing.Build(_document.Paragraphs, index.LetterHeadings);
            if (lines.Count == 0) { _body.AppendLine(@"\noindent " + Escape(Indexing.NoEntries) + @"\par"); _body.AppendLine(); return; }
            _packages.Add("refcount");
            _indexMacros = true;
            if (index.Columns > 1)
            {
                _packages.Add("multicol");
                _body.AppendLine(@"\begin{multicols}{" + index.Columns + "}");
            }
            foreach (var line in lines)
            {
                if (line.Heading)
                {
                    _body.AppendLine(@"\par\medskip\noindent\textbf{" + Escape(line.Text) + @"}\par\nopagebreak");
                    continue;
                }
                var sb = new StringBuilder(@"\noindent\hangindent=" + line.Level * 12 + @"pt\hangafter=1 ");
                if (line.Level > 1) sb.Append(@"\hspace*{" + (line.Level - 1) * 12 + "pt}");
                sb.Append(Escape(line.Text));
                if (line.Marks.Count > 0)
                {
                    sb.Append(index.RightAlign ? @"\swidxentry{\dotfill}" : @"\swidxentry{, }");
                    foreach (var mark in line.Marks)
                        if (_markLabelAt.TryGetValue(mark, out var label)) sb.Append(@"\swidxpage{swidx").Append(label).Append('}');
                }
                if (line.Sees.Count > 0) sb.Append(index.RightAlign && line.Marks.Count == 0 ? @"\dotfill " : ". ").Append(Escape(string.Join("; ", line.Sees)));
                _body.AppendLine(sb.Append(@"\par").ToString());
            }
            if (index.Columns > 1) _body.AppendLine(@"\end{multicols}");
            _body.AppendLine();
        }

        /// <summary>
        /// A stat block as the editor sets it: in a shaded box barred top and
        /// foot, the name large in the accent colour, rules, the abilities in a
        /// table, the sections under ruled headings.
        /// </summary>
        private void WriteStatBlock(StatBlockContent block)
        {
            // DCC's line: a paragraph in an environment that does nothing but carry the creature for #Writer.
            if (block.Kind == StatBlockKind.Line)
            {
                _dccLines = true;
                var line = block.Lines()[0];
                _body.AppendLine(@"\begin{swdccstat}{" + block.ToBase64() + "}");
                _body.AppendLine(string.Concat(line.Spans.Select(s => s.Bold ? @"\textbf{" + Escape(s.Text) + "}" : Escape(s.Text))) + @"\par");
                _body.AppendLine(@"\end{swdccstat}");
                _body.AppendLine();
                return;
            }

            _packages.Add("tcolorbox");
            _statBlocks = true;
            var accent = Colour(StatLine.Accent);
            Colour(StatLine.Background);
            string Tex(string text) => Escape(text).Replace(StatBlockContent.Minus.ToString(), "$-$");
            string Spans(StatLine line) => string.Concat(line.Spans.Select(s =>
                s.Bold && s.Italic ? @"\textbf{\textit{" + Tex(s.Text) + "}}" : s.Bold ? @"\textbf{" + Tex(s.Text) + "}" : s.Italic ? @"\textit{" + Tex(s.Text) + "}" : Tex(s.Text)));

            _body.AppendLine(@"\begin{swstatblock}{" + block.ToBase64() + "}");
            var lines = block.Lines();
            for (var k = 0; k < lines.Count; k++)
            {
                var line = lines[k];
                switch (line.Kind)
                {
                    case StatLineKind.Name:
                        _body.AppendLine(@"{\Large\bfseries\color{" + accent + "}" + Tex(line.Text) + @"\par}");
                        break;
                    case StatLineKind.Rule:
                        _body.AppendLine(@"{\color{" + accent + @"}\rule[0.6ex]{\linewidth}{0.6pt}\par}");
                        break;
                    case StatLineKind.AbilityHeader:
                    {
                        // The header and the two rows after it, as one table.
                        string Head() => @" & & {\tiny\color{" + accent + @"}MOD} & {\tiny\color{" + accent + @"}SAVE}";
                        var rows = lines.Skip(k + 1).TakeWhile(l => l.Kind == StatLineKind.Abilities).ToList();
                        _body.AppendLine(@"{\setlength{\tabcolsep}{2pt}\noindent\begin{tabular*}{\linewidth}{@{\extracolsep{\fill}}lrrrlrrrlrrr@{}}");
                        _body.AppendLine(string.Join(" &", Enumerable.Repeat(Head(), 3)) + @" \\");
                        foreach (var row in rows)
                            _body.AppendLine(string.Join(" & ", row.Abilities!.Select(a =>
                                @"\textbf{" + a.Label + "} & " + a.Score + " & " + Tex(a.Modifier) + " & " + Tex(a.Save))) + @" \\");
                        _body.AppendLine(@"\end{tabular*}\par}");
                        k += rows.Count;
                        break;
                    }
                    case StatLineKind.SectionHeading:
                        _body.AppendLine(@"{\large\color{" + accent + @"}\textsc{" + Tex(line.Text) + @"}\par}");
                        _body.AppendLine(@"{\color{" + accent + @"}\vspace{-0.8ex}\rule{\linewidth}{0.4pt}\par}");
                        break;
                    default:
                        _body.AppendLine(Spans(line) + @"\par");
                        break;
                }
            }
            _body.AppendLine(@"\end{swstatblock}");
            _body.AppendLine();
        }

        /// <summary>The styles LaTeX has structure for; any other (an adventure's) is marked with \swstyle and written with its look.</summary>
        // The styles LaTeX's own structure says by itself; any other is marked by its name (\swstyle) to be read back as it was.
        private static bool Structural(string? style) =>
            style is null or StyleSheet.NormalStyle or "Title" or "Quote" || StyleSheet.IsBuiltIn(style);


        private bool _marksStyles;

        // Each caption label's count so far: the writer goes through in order, as the editor counts.
        private readonly Dictionary<string, int> _sequences = new(StringComparer.OrdinalIgnoreCase);

        private string NextSequence(SequenceContent sequence)
        {
            var key = Captions.FieldLabel(sequence.Label);
            _sequences[key] = _sequences.TryGetValue(key, out var n) ? n + 1 : 1;
            return SharpWriter.Model.PageNumbering.Format(_sequences[key], sequence.Format);
        }

        /// <summary>\swstyle{Name}, which LaTeX ignores and #Writer reads back as the paragraph's style; empty for a structural style.</summary>
        private string StyleMark(ParagraphFormat format)
        {
            if (Structural(format.StyleName)) return "";
            _marksStyles = true;
            return @"\swstyle{" + Escape(format.StyleName) + "}";
        }

        private void OpenLists(ParagraphFormat pf)
        {
            var depth = Math.Clamp(pf.ListLevel, 0, 3) + 1;   // LaTeX nests lists four deep
            while (_lists.Count > depth) CloseList();
            if (_lists.Count == depth && _lists[^1] != pf.List) CloseList();
            while (_lists.Count < depth)
            {
                _lists.Add(pf.List);
                _body.AppendLine(new string(' ', 2 * (_lists.Count - 1)) + (pf.List == ListKind.Number ? @"\begin{enumerate}" : @"\begin{itemize}"));

                // A level skipped on the way down still needs an item to hold the next: an empty one.
                if (_lists.Count < depth) _body.AppendLine(new string(' ', 2 * _lists.Count) + @"\item[]");
            }
        }

        private void CloseList()
        {
            var kind = _lists[^1];
            _lists.RemoveAt(_lists.Count - 1);
            _body.AppendLine(new string(' ', 2 * _lists.Count) + (kind == ListKind.Number ? @"\end{enumerate}" : @"\end{itemize}"));
            if (_lists.Count == 0) _body.AppendLine();
        }

        private void CloseLists()
        {
            while (_lists.Count > 0) CloseList();
        }

        // ---- runs ----------------------------------------------------------

        /// <summary>A paragraph's runs: text escaped and formatted, pictures and equations in place.</summary>
        private string Runs(Paragraph paragraph, bool keepSize = true)
        {
            // Only what differs from the paragraph's style is written: a heading's
            // bold is \section's, and the body font is the document's. A style
            // LaTeX has nothing for is written as what it looks like, against Normal.
            var style = _document.Styles.Get(Structural(paragraph.Format.StyleName) ? paragraph.Format.StyleName : StyleSheet.NormalStyle).Character;
            var sb = new StringBuilder();

            // A link: hyperref's \href around its text.
            string? link = null;
            void Link(string? address)
            {
                if (address == link) return;
                if (link != null) sb.Append('}');
                if (address != null)
                {
                    _links = true;
                    sb.Append(Hyperlinks.IsInternal(address)
                        ? @"\hyperlink{" + TargetName(Hyperlinks.HeadingName(address)) + "}{"   // a place in the document
                        : @"\href{" + UrlText(address) + "}{");
                }
                link = address;
            }

            foreach (var run in paragraph.Runs)
            {
                Link(run.Note == null ? run.Format.Link : null);
                if (run.Equation is { } equation)
                {
                    sb.Append(equation.Display ? @"\[ " + equation.Latex + @" \]" : "$" + equation.Latex + "$");
                    continue;
                }
                if (run.Note is { } note)
                {
                    // A footnote is LaTeX's own; an endnote is the endnotes package's.
                    if (note.Kind == NoteKind.Endnote) _packages.Add("endnotes");
                    var text = string.Join(@" \par ", note.Paragraphs.Select(p => Runs(p, keepSize: false)));   // LaTeX sets a note \footnotesize itself
                    sb.Append(note.Kind == NoteKind.Footnote ? @"\footnote{" : @"\endnote{").Append(text).Append('}');
                    continue;
                }
                if (run.Image is { } image)
                {
                    if (image.IsFloating || image.Data.Length == 0) continue;
                    _packages.Add("graphicx");
                    sb.Append($@"\includegraphics[width={Points(image.Width)},height={Points(image.Height)}]{{{_pictureFile(image)}}}");
                    continue;
                }
                if (run.CrossRef is { } reference)
                {
                    sb.Append(CrossRef(paragraph, run, reference, keepSize, style));
                    continue;
                }
                if (run.Sequence is { } sequence)
                {
                    sb.Append(Formatted(new Run(NextSequence(sequence), run.Format), keepSize, style));   // in the lettering of the words beside it
                    continue;
                }
                if (run.Citation is { } citation)
                {
                    sb.Append(Formatted(new Run(Citations.Shown(_document, citation), run.Format), keepSize, style));   // what it shows, in the lettering of the words beside it
                    continue;
                }
                if (run.DateField is { } date)
                {
                    sb.Append(Formatted(new Run(DateFields.Shown(date, _document.Properties), run.Format), keepSize, style));   // the date as it is when written
                    continue;
                }
                if (run.IsIndexMark)
                {
                    if (_markLabels.TryGetValue(run, out var label)) sb.Append(@"\label{swidx").Append(label).Append('}');
                    continue;
                }
                if (run.Text.Length > 0) sb.Append(Formatted(run, keepSize, style));
            }
            Link(null);
            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// A cross-reference: the heading's words or which way it is, linked to
        /// it with \hyperlink; its page, LaTeX's own \pageref to the heading's
        /// \label, worked out as LaTeX sets the pages. To no heading, Word's words.
        /// </summary>
        private string CrossRef(Paragraph paragraph, Run run, CrossRefContent reference, bool keepSize, CharacterFormat style)
        {
            var index = 0;
            while (index < _document.Paragraphs.Count && !ReferenceEquals(_document.Paragraphs[index], paragraph)) index++;
            var words = CrossReferences.Shown(_document, index, reference, null);
            if (Hyperlinks.Target(_document, reference.Address) is not { } heading) return Formatted(new Run(words, run.Format), keepSize, style);

            _links = true;
            var name = TargetName(DocumentOutline.Display(_document.Paragraphs[heading]));
            return reference.Kind == CrossRefKind.Page
                ? @"\pageref{" + name + "}"
                : @"\hyperlink{" + name + "}{" + Formatted(new Run(words, run.Format), keepSize, style) + "}";
        }

        /// <summary>Whether the document has a link, so hyperref is needed whatever its properties.</summary>
        private bool _links;

        private HashSet<string>? _targets;

        /// <summary>The headings links go to, as slugs.</summary>
        private HashSet<string> Targets => _targets ??= _document.Paragraphs.SelectMany(p => p.Runs)
            .Select(r => r.CrossRef?.Address ?? r.Format.Link).Where(l => l != null && Hyperlinks.IsInternal(l))
            .Select(l => Hyperlinks.Slug(Hyperlinks.HeadingName(l!))).ToHashSet();

        /// <summary>A heading's name as hyperref's: its slug, which LaTeX takes as it is.</summary>
        private static string TargetName(string heading) => Hyperlinks.Slug(heading).Replace('_', '-');

        /// <summary>An address as \href's argument: # % & _ ~ escaped as hyperref wants, braces and backslashes as %-codes.</summary>
        private static string UrlText(string address) =>
            address.Replace("\\", "%5C").Replace("{", "%7B").Replace("}", "%7D")
                   .Replace("#", @"\#").Replace("%", @"\%").Replace("&", @"\&").Replace("_", @"\_").Replace("~", @"\~");

        private string Formatted(Run run, bool keepSize, CharacterFormat style)
        {
            var f = run.Format;
            if (f.Hidden) return "";   // hidden text is never typeset
            var text = Escape(run.Text);
            if (text.Trim().Length == 0) return text;

            if (f.FontFamily != style.FontFamily && IsMonospace(f.FontFamily)) text = @"\texttt{" + text + "}";
            if (f.Underline && !style.Underline)
            {
                // ulem's: double, wavy, dotted, dashed, else one line (a thick one too).
                _packages.Add("ulem");
                text = f.UnderlineStyle switch
                {
                    UnderlineStyle.Double => @"\uuline{",
                    UnderlineStyle.Wavy => @"\uwave{",
                    UnderlineStyle.Dotted => @"\dotuline{",
                    UnderlineStyle.Dashed => @"\dashuline{",
                    _ => @"\uline{",
                } + text + "}";
            }
            if (f.SmallCaps && !style.SmallCaps) text = @"\textsc{" + text + "}";
            if (f.AllCaps && !style.AllCaps) text = @"\MakeUppercase{" + text + "}";
            if (f.Position == VerticalPosition.Superscript) text = @"\textsuperscript{" + text + "}";
            else if (f.Position == VerticalPosition.Subscript) text = @"\textsubscript{" + text + "}";
            if (f.Strikethrough && !style.Strikethrough) { _packages.Add("ulem"); text = @"\sout{" + text + "}"; }
            if (f.Italic && !style.Italic) text = @"\textit{" + text + "}";
            if (f.Bold && !style.Bold) text = @"\textbf{" + text + "}";
            // Plain where the style is not: a heading's word that is not bold.
            if (!f.Italic && style.Italic) text = @"\textup{" + text + "}";
            if (!f.Bold && style.Bold) text = @"\textmd{" + text + "}";
            if (!string.IsNullOrEmpty(f.Foreground) && f.Foreground != style.Foreground &&
                !string.Equals(f.Foreground.TrimStart('#'), "000000", StringComparison.OrdinalIgnoreCase))
            {
                _packages.Add("xcolor");
                text = @"\textcolor[HTML]{" + Hex(f.Foreground) + "}{" + text + "}";
            }
            if (!string.IsNullOrEmpty(f.Highlight))
            {
                _packages.Add("xcolor");
                text = @"\colorbox[HTML]{" + Hex(f.Highlight) + "}{" + text + "}";
            }
            if (keepSize && Math.Abs(f.FontSize - _baseSize) > 0.25)
                text = @"{\fontsize{" + Points(f.FontSize) + "}{" + Points(f.FontSize * 1.2) + @"}\selectfont " + text + "}";
            return text;
        }

        private static string Hex(string colour)
        {
            var h = colour.TrimStart('#');
            return (h.Length == 8 ? h[2..] : h).ToUpperInvariant();
        }

        private static bool IsMonospace(string family) =>
            family is "Consolas" or "Courier New" or "Courier" or "Lucida Console" or "Cascadia Mono" or "Cascadia Code";

        // ---- tables --------------------------------------------------------

        /// <summary>
        /// A table as tabular: a p{} column for each of its widths, rules where
        /// it has borders, \multicolumn and \multirow for merged cells, shaded
        /// header rows, and a table nested in a cell written in place.
        /// </summary>
        private void WriteTable(TableRegion table, double width, int depth = 0)
        {
            var format = table.Format;
            var widths = format.ResolveWidths(width);
            var ruled = format.BorderWidth > 0;
            var bar = ruled ? "|" : "";
            var paragraphs = _document.Paragraphs;
            var nested = TableRegions.InnerTables(paragraphs, table);
            const double gap = 12;   // \tabcolsep either side of each cell

            _packages.Add("array");
            if (depth == 0) _body.Append(@"\noindent");
            _body.Append(@"\begin{tabular}{" + bar + string.Join(bar, widths.Select(w => "p{" + Points(Math.Max(6, w - gap)) + "}")) + bar + "}\n");
            if (ruled) _body.AppendLine(@"\hline");

            for (var row = 0; row < table.RowCount; row++)
            {
                if (format.IsHeaderRow(row) && !string.IsNullOrEmpty(format.HeaderShading))
                {
                    _packages.Add("xcolor");
                    _packages.Add("colortbl");
                    _body.Append(@"\rowcolor[HTML]{" + Hex(format.HeaderShading) + "} ");
                }

                var cells = new List<string>();
                for (var column = 0; column < table.ColumnCount;)
                {
                    var owner = table.CellAt(row, column)!;
                    var span = owner.ColumnSpan;
                    var spanWidth = 0.0;
                    for (var c = owner.Column; c <= owner.LastColumn; c++) spanWidth += widths[Math.Min(c, widths.Count - 1)];

                    // A continuing row of a vertical merge is empty here; its text is in the first.
                    var content = owner.Row == row ? CellText(table, owner, nested, spanWidth, depth) : "";
                    if (owner.RowSpan > 1 && owner.Row == row)
                    {
                        _packages.Add("multirow");
                        content = @"\multirow{" + owner.RowSpan + "}{=}{" + content + "}";
                    }
                    if (span > 1)
                    {
                        var left = column == 0 ? bar : "";
                        content = @"\multicolumn{" + span + "}{" + left + "p{" + Points(Math.Max(6, spanWidth - gap)) + "}" + bar + "}{" + content + "}";
                    }
                    cells.Add(content);
                    column = owner.LastColumn + 1;
                }

                _body.Append(string.Join(" & ", cells)).Append(@" \\");
                if (ruled) _body.Append(' ').Append(RowRule(table, row));
                _body.Append('\n');
            }
            _body.Append(@"\end{tabular}");
            if (depth == 0) _body.Append("\n\n");
        }

        /// <summary>The rule under a row: \hline, or \cline round the columns a merge carries on through.</summary>
        private static string RowRule(TableRegion table, int row)
        {
            if (row == table.RowCount - 1) return @"\hline";
            var open = new List<(int From, int To)>();
            int? start = null;
            for (var column = 0; column < table.ColumnCount; column++)
            {
                var continues = table.CellAt(row, column) is { } cell && cell.LastRow > row;
                if (!continues && start == null) start = column;
                if (continues && start != null) { open.Add((start.Value, column - 1)); start = null; }
            }
            if (start != null) open.Add((start.Value, table.ColumnCount - 1));
            if (open.Count == 1 && open[0] == (0, table.ColumnCount - 1)) return @"\hline";
            return string.Join("", open.Select(r => @"\cline{" + (r.From + 1) + "-" + (r.To + 1) + "}"));
        }

        private IReadOnlyList<string>? _cellMarkers;

        /// <summary>Each paragraph's list marker, worked out once.</summary>
        private IReadOnlyList<string> CellMarkers => _cellMarkers ??= _document.ListMarkers();

        private string CellText(TableRegion table, TableCellRef owner, IReadOnlyList<TableRegion> nested, double width, int depth)
        {
            var paragraphs = _document.Paragraphs;
            var indices = table.Cell(owner.Row, owner.Column);
            var parts = new List<string>();
            for (var k = 0; k < indices.Count; k++)
            {
                var index = indices[k];
                if (nested.FirstOrDefault(t => t.Contains(index)) is { } inner)
                {
                    var saved = _body.Length;
                    WriteTable(inner, width - 12, depth + 1);
                    parts.Add(_body.ToString(saved, _body.Length - saved));
                    _body.Length = saved;
                    while (k + 1 < indices.Count && inner.Contains(indices[k + 1])) k++;
                    continue;
                }

                var paragraph = paragraphs[index];
                var text = paragraph.Runs is [{ Equation: { Display: true } display }]
                    ? @"\[ " + display.Latex + @" \]"
                    : Runs(paragraph);
                // A list item in a cell: its marker in a box before it (a list environment is not for a tabular's cell).
                var marker = CellMarkers[index];
                if (marker.Length > 0) text = @"\makebox[1.4em][l]{" + (paragraph.Format.List == ListKind.Bullet ? @"\textbullet" : Escape(marker)) + "}" + text;
                if (paragraph.Format.Alignment == ParagraphAlignment.Center && text.Length > 0) text = @"\centering " + text;
                else if (paragraph.Format.Alignment == ParagraphAlignment.Right && text.Length > 0) text = @"\RaggedLeft " + text;
                parts.Add(text);
            }

            // Trailing empty paragraphs say nothing in a cell.
            while (parts.Count > 1 && parts[^1].Length == 0) parts.RemoveAt(parts.Count - 1);
            return string.Join(@" \par ", parts);
        }
    }
}
