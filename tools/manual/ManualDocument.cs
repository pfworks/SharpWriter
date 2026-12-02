using System.Text.RegularExpressions;
using System.Xml.Linq;
using SharpWriter;
using SharpWriter.Keyboard;
using SharpWriter.Model;
using static manual.Markdown;

namespace manual;

/// <summary>
/// The manual as a #Writer document, exported to PDF by #Writer itself
/// (<see cref="PdfExporter"/>): a cover, the contents (a live table of
/// contents, its page numbers the layout's and each line a link), then a
/// section for each chapter, its name in the running header and the page in
/// the footer. A cross-reference is two of #Writer's own — the heading's words
/// and its page — so it is a link with the right page number. Figures sit in a
/// borderless table with their captions, so the two are never parted, and a
/// heading that would end a page starts the next one.
///
/// Directives make tables from the app itself:
/// <c>@functionkeys</c>, <c>@wordstar</c>, <c>@emacs</c>, <c>@menus</c>,
/// <c>@structures</c>, <c>@symbols</c>, <c>@gallery name|Caption; ...</c>,
/// <c>@pagebreak</c>, and <c>@appendices</c>, after which chapters are lettered.
/// </summary>
static class ManualDocument
{
    // The house style.
    const string Body = "Segoe UI";
    const string Mono = "Consolas";
    const string Ink = "#1E2228";
    const string Muted = "#5B6573";
    const string Accent = "#1F5FA8";
    const string AccentDark = "#163F70";
    const string Wash = "#EEF4FB";
    const string Rule = "#D5DCE5";
    const string KeyBack = "#E6EAF0";
    const string CodeBack = "#F3F5F8";
    const string CodeInk = "#7A2E2E";

    /// <summary>US Letter, as the manual has always been; the text 480 points wide.</summary>
    static readonly PageSetup Page = PageSetup.Default with
    {
        Paper = PaperSize.Letter, MarginLeft = 66, MarginRight = 66, MarginTop = 64, MarginBottom = 60,
    };

    const double TextWidth = 480;

    /// <summary>A keycap's padding: a space no line breaks at.</summary>
    static readonly string Tight = ((char)0x00A0).ToString();

    /// <summary>Between a heading's number and its words: an en space.</summary>
    static readonly string Gap = ((char)0x2002).ToString();

    sealed record Chapter(string Number, string Title, string Id, List<Block> Blocks);

    /// <summary>A heading an @ref can name: its words as the document has them, and what kind it is.</summary>
    sealed record Target(string Words, string Kind);

    static readonly CharacterFormat Text = CharacterFormat.Default with { FontFamily = Body, FontSize = 10, Foreground = Ink };
    static readonly ParagraphFormat Plain = ParagraphFormat.Default with { SpaceAfter = 6, LineSpacing = 1.05 };

    static string _shots = "";
    static string _menuXaml = "";
    static StyleSheet _styles = StyleSheet.CreateDefault();
    static readonly List<string> Problems = new();
    static readonly Dictionary<string, Target> Targets = new();
    static List<Paragraph> _out = new();
    static int _table;
    static int _figure;
    static string _chapterNumber = "";
    static bool _breakNext;

    /// <summary>The manual, laid out; what went wrong, if anything.</summary>
    public static (TextDocument Document, List<string> Problems) Build(List<Block> blocks, string shots, string menuXaml)
    {
        _shots = shots;
        _menuXaml = menuXaml;
        Problems.Clear();
        Targets.Clear();
        _table = 0;
        _styles = Styles();

        var chapters = Split(blocks);
        foreach (var chapter in chapters)
        {
            var appendix = char.IsLetter(chapter.Number[0]);
            Targets[chapter.Id] = new Target(chapter.Number + Gap + chapter.Title, appendix ? "Appendix" : "Chapter");
            var section = 0;
            foreach (var h in chapter.Blocks.OfType<Heading>())
                Targets[h.Id] = h.Level == 2 ? new Target($"{chapter.Number}.{++section}{Gap}{h.Text}", "section") : new Target(h.Text, "topic");
        }

        // A heading named twice is found by its first: an @ref to a later one would go wrong.
        foreach (var twice in Targets.GroupBy(t => Hyperlinks.Slug(t.Value.Words)).Where(g => g.Count() > 1))
            foreach (var (id, _) in twice.Skip(1))
                if (blocks.OfType<Para>().Any(p => p.Text.Contains($"@ref({id})")) || blocks.OfType<ListBlock>().Any(l => l.Items.Any(i => i.Text.Contains($"@ref({id})"))))
                    Problems.Add($"@ref({id}): another heading has the same words, “{Targets[id].Words}”");

        var sections = new List<(SectionFormat Format, List<Paragraph> Paragraphs)>
        {
            // The cover is a picture the size of the page: its section has no margins.
            (Section(null) with { Setup = Page with { MarginLeft = 0, MarginRight = 0, MarginTop = 0, MarginBottom = 0 } }, Cover()),
            (Section("Contents"), Contents()),
        };
        foreach (var chapter in chapters)
        {
            var appendix = char.IsLetter(chapter.Number[0]);
            sections.Add((Section($"{(appendix ? "Appendix" : "Chapter")} {chapter.Number} · {chapter.Title}"), ChapterParagraphs(chapter)));
        }

        // Each section ends at its last paragraph's mark; the last is the document's own.
        var paragraphs = new List<Paragraph>();
        for (var i = 0; i < sections.Count; i++)
        {
            var (format, list) = sections[i];
            if (i < sections.Count - 1) list[^1] = list[^1].WithFormat(list[^1].Format with { SectionEnd = format });
            paragraphs.AddRange(list);
        }

        var document = new TextDocument(paragraphs)
        {
            Styles = _styles,
            FinalSection = sections[^1].Format,
            Properties = new DocumentProperties
            {
                Title = "#Writer User Manual",
                Subject = "How to use #Writer, version " + Version(),
                Author = "#Writer",
                Keywords = "#Writer, word processor, manual",
            },
        };
        return (document, Problems.ToList());
    }

    public static string Version()
    {
        var v = typeof(MainWindow).Assembly.GetName().Version;
        return v == null ? "" : $"{v.Major}.{v.Minor}.{v.Build}";
    }

    /// <summary>The styles: the body in Segoe UI, the headings in the house blues.</summary>
    static StyleSheet Styles()
    {
        var styles = StyleSheet.CreateDefault(Text);
        ParagraphStyle Restyle(string name, double size, string colour, double before, double after) =>
            styles.Get(name) with
            {
                Character = Text with { FontSize = size, Bold = true, Foreground = colour },
                Paragraph = styles.Get(name).Paragraph with { SpaceBefore = before, SpaceAfter = after, LineSpacing = 1.0 },
            };
        return styles
            .With(styles.Get(StyleSheet.NormalStyle) with { Character = Text, Paragraph = Plain })
            .With(Restyle("Heading 1", 26, AccentDark, 0, 16))
            .With(Restyle("Heading 2", 15, AccentDark, 14, 5))
            .With(Restyle("Heading 3", 11.5, Ink, 9, 3));
    }

    /// <summary>A section: the page, and the running header naming it (none on the cover).</summary>
    static SectionFormat Section(string? name)
    {
        var small = Text with { FontSize = 8, Foreground = Muted };
        return new SectionFormat
        {
            Setup = Page,
            Break = SectionStart.NextPage,
            Header = name == null ? PageFurniture.Empty : new PageFurniture { Left = "#Writer User Manual", Right = name, Format = small },
            Footer = name == null ? PageFurniture.Empty : new PageFurniture { Center = PageFields.Page, Format = small with { FontSize = 8.5 } },
        };
    }

    /// <summary>Chapters at each <c># heading</c>; after <c>@appendices</c>, lettered.</summary>
    static List<Chapter> Split(List<Block> blocks)
    {
        var chapters = new List<Chapter>();
        var appendices = false;
        var number = 0;
        var letter = 'A';
        foreach (var block in blocks)
        {
            if (block is Directive { Name: "appendices" }) { appendices = true; continue; }
            if (block is Heading { Level: 1 } h)
            {
                var label = appendices ? (letter++).ToString() : (++number).ToString();
                chapters.Add(new Chapter(label, h.Text, h.Id, new List<Block>()));
                continue;
            }
            if (chapters.Count == 0) { Problems.Add("text before the first chapter is ignored"); continue; }
            chapters[^1].Blocks.Add(block);
        }
        return chapters;
    }

    // ========================================
    // COVER AND CONTENTS
    // ========================================

    /// <summary>The cover: the box-front picture (<see cref="manual.Cover"/>), or, without it, the plain one.</summary>
    static List<Paragraph> Cover()
    {
        _out = new List<Paragraph>();

        // The whole page: a line no taller than the page still fits on it.
        if (File.Exists(Path.Combine(_shots, "cover.png")) && Picture("cover", manual.Cover.Width) is { } art)
        {
            Add(new[] { art }, Plain with { SpaceAfter = 0, LineSpacing = 1.0, Alignment = ParagraphAlignment.Center });
            return _out;
        }

        var band = new ParagraphBox { Fill = AccentDark, Edges = BoxEdges.None };
        var pale = "#CFE0F5";
        var white = Text with { Foreground = "#FFFFFF" };
        Add(new[] { new Run(" ", white with { FontSize = 20 }) }, Plain with { Box = band, SpaceAfter = 0, IndentLeft = 18 });
        Add(new[] { new Run("#Writer", white with { FontSize = 54, Bold = true }) }, Plain with { Box = band, SpaceAfter = 0, IndentLeft = 18 });
        Add(new[] { new Run("User Manual", white with { FontSize = 26, Foreground = pale }) }, Plain with { Box = band, SpaceAfter = 0, IndentLeft = 18 });
        Add(new[] { new Run($"Version {Version()}  ·  {DateTime.Now:MMMM yyyy}", white with { FontSize = 11, Foreground = pale }) },
            Plain with { Box = band, SpaceBefore = 12, SpaceAfter = 0, IndentLeft = 18 });
        Add(new[] { new Run(" ", white with { FontSize = 14 }) }, Plain with { Box = band, SpaceAfter = 24, IndentLeft = 18 });

        Add(new[]
        {
            new Run("A word processor in the spirit of Word for Windows 1.1a: rich text, tables, pictures, " +
                    "equations, footnotes, sections and columns — and, when you want it, an 80 × 25 text screen, " +
                    "phosphor themes and WordStar keys.", Text with { FontSize = 12, Foreground = Muted }),
        }, Plain with { LineSpacing = 1.15, SpaceAfter = 22 });

        if (Picture("window-page", TextWidth) is { } shot) Add(new[] { shot }, Plain with { Alignment = ParagraphAlignment.Center });
        return _out;
    }

    static List<Paragraph> Contents()
    {
        _out = new List<Paragraph>();
        Add(new[] { new Run("Contents", Text with { FontSize = 26, Bold = true, Foreground = AccentDark }) }, Plain with { SpaceAfter = 10 });
        Add(new[] { Run.ForToc(new TocContent { Title = "", Levels = 2 }, Text with { FontSize = 10 }) }, Plain);
        return _out;
    }

    // ========================================
    // CHAPTERS
    // ========================================

    static List<Paragraph> ChapterParagraphs(Chapter chapter)
    {
        _out = new List<Paragraph>();
        _figure = 0;
        _chapterNumber = chapter.Number;
        var heading = _styles.Get("Heading 1");
        Add(new[]
        {
            new Run(chapter.Number + Gap, heading.Character with { Foreground = Accent }),
            new Run(chapter.Title, heading.Character),
        }, StyleSheet.ApplyTo(ParagraphFormat.Default, heading));

        foreach (var block in chapter.Blocks) Render(block);
        if (_out.Count == 1) Add(Array.Empty<Run>(), Plain);
        return _out;
    }

    static void Render(Block block)
    {
        switch (block)
        {
            case Heading { Level: 2 } h:
            {
                var style = _styles.Get("Heading 2");
                var number = Targets[h.Id].Words[..Targets[h.Id].Words.IndexOf(Gap, StringComparison.Ordinal)];
                Add(new[] { new Run(number + Gap, style.Character with { Foreground = Accent }), new Run(h.Text, style.Character) },
                    StyleSheet.ApplyTo(ParagraphFormat.Default, style));
                break;
            }

            case Heading h:
            {
                var style = _styles.Get("Heading 3");
                Add(new[] { new Run(h.Text, style.Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, style));
                break;
            }

            case Para p:
                Add(Inline(p.Text, Text), Plain);
                break;

            case ListBlock list:
                foreach (var (depth, text) in list.Items)
                    Add(Inline(text, Text), Plain with
                    {
                        List = list.Ordered ? ListKind.Number : ListKind.Bullet,
                        ListLevel = Math.Min(depth, 8),
                        SpaceAfter = 3,
                    });
                LastSpaceAfter(7);
                break;

            case Table table:
                Grid(table.Header, table.Rows.Select(r => r.ToList()).ToList());
                break;

            case Markdown.Image image:
                Figure(image.Shot, image.Caption, image.WidthShare);
                break;

            case Callout callout:
                Add(Inline(callout.Text, Text), Plain with
                {
                    Box = new ParagraphBox { Fill = Wash, Border = Accent, BorderWidth = 3, Edges = BoxEdges.Left },
                    SpaceBefore = 3, SpaceAfter = 9, IndentLeft = 10, IndentRight = 8,
                });
                break;

            case Code code:
                Add(new[] { new Run(code.Text.Replace("\r\n", "\n").Replace('\n', TextDocument.LineBreak), Text with { FontFamily = Mono, FontSize = 8.5 }) },
                    Plain with { Box = new ParagraphBox { Fill = CodeBack, Border = Rule, BorderWidth = 0.5 }, SpaceBefore = 3, SpaceAfter = 9 });
                break;

            case Directive d:
                RenderDirective(d);
                break;
        }
    }

    /// <summary>A paragraph added, after a page break if one was asked for.</summary>
    static void Add(IReadOnlyList<Run> runs, ParagraphFormat format)
    {
        if (_breakNext) { format = format with { BreakBefore = BreakKind.Page }; _breakNext = false; }
        _out.Add(new Paragraph(runs.ToList(), format));
    }

    static void LastSpaceAfter(double points) => _out[^1] = _out[^1].WithFormat(_out[^1].Format with { SpaceAfter = points });

    // ========================================
    // TEXT
    // ========================================

    static readonly Regex Token = new(@"\*\*(.+?)\*\*|\*([^*\s][^*]*?)\*|`([^`]+)`|\[\[(.+?)\]\]|@ref\(([\w-]+)\)");

    /// <summary>A line of the dialect's inline markup, as runs in <paramref name="basis"/>'s lettering.</summary>
    static List<Run> Inline(string text, CharacterFormat basis)
    {
        var runs = new List<Run>();
        var at = 0;
        foreach (Match m in Token.Matches(text))
        {
            if (m.Index > at) runs.Add(new Run(text[at..m.Index], basis));
            at = m.Index + m.Length;

            if (m.Groups[1].Success) runs.AddRange(Inline(m.Groups[1].Value, basis with { Bold = true }));
            else if (m.Groups[2].Success) runs.AddRange(Inline(m.Groups[2].Value, basis with { Italic = true }));
            else if (m.Groups[3].Success)
                runs.Add(new Run(m.Groups[3].Value, basis with { FontFamily = Mono, FontSize = basis.FontSize - 0.8, Foreground = CodeInk, Highlight = CodeBack, Bold = false }));
            else if (m.Groups[4].Success) runs.AddRange(Keys(m.Groups[4].Value, basis));
            else if (m.Groups[5].Success) runs.AddRange(Reference(m.Groups[5].Value, basis));
        }
        if (at < text.Length) runs.Add(new Run(text[at..], basis));
        return runs;
    }

    /// <summary>Keys as keycaps: Ctrl+Shift+S becomes three, joined by small plus signs.</summary>
    static IEnumerable<Run> Keys(string keys, CharacterFormat basis)
    {
        var parts = keys.Split('+', StringSplitOptions.RemoveEmptyEntries);
        if (keys.EndsWith("++")) parts = parts.Append("+").ToArray();
        for (var i = 0; i < parts.Length; i++)
        {
            if (i > 0) yield return new Run("+", basis with { FontSize = basis.FontSize - 1.5, Foreground = Muted, Bold = false });
            yield return new Run(Tight + parts[i] + Tight, basis with { FontFamily = Mono, FontSize = basis.FontSize - 1.2, Bold = true, Highlight = KeyBack, Foreground = "#1B2430" });
        }
    }

    /// <summary>
    /// A cross-reference: the heading's words and its page, both #Writer's
    /// own cross-references, so both are links and the page is the layout's.
    /// "Chapter 3 Documents and files (page 12)"; a topic in quotes.
    /// </summary>
    static IEnumerable<Run> Reference(string id, CharacterFormat basis)
    {
        if (!Targets.TryGetValue(id, out var target))
        {
            Problems.Add($"@ref({id}): no such heading");
            yield return new Run(id, basis);
            yield break;
        }
        var linked = basis with { Foreground = Accent };
        if (target.Kind is "Chapter" or "Appendix") yield return new Run(target.Kind + " ", linked);
        if (target.Kind == "topic") yield return new Run("“", linked);
        yield return Run.ForCrossRef(new CrossRefContent(target.Words), linked);
        if (target.Kind == "topic") yield return new Run("”", linked);
        yield return new Run(" (page ", basis);
        yield return Run.ForCrossRef(new CrossRefContent(target.Words, CrossRefKind.Page), basis);
        yield return new Run(")", basis);
    }

    // ========================================
    // TABLES
    // ========================================

    /// <summary>
    /// A table: the header row in the accent, white; then the rows, ruled.
    /// Columns share the width by how much they hold, within bounds, unless told.
    /// </summary>
    static void Grid(IReadOnlyList<string> header, List<List<string>> rows, float[]? shares = null)
    {
        shares ??= Enumerable.Range(0, header.Count).Select(c =>
            (float)Math.Clamp(rows.Select(r => c < r.Count ? r[c].Length : 0).Append(header[c].Length + 3).Max(), 9, 60)).ToArray();
        var cells = new List<List<Run>[]>
        {
            header.Select(h => Inline(h, Text with { FontSize = 9, Bold = true, Foreground = "#FFFFFF" })).ToArray(),
        };
        cells.AddRange(rows.Select(r => Enumerable.Range(0, header.Count).Select(c => Inline(c < r.Count ? r[c] : "", Text with { FontSize = 9 })).ToArray()));
        Cells(cells, shares, headerRows: 1, border: 0.5);
    }

    /// <summary>A table of runs, a list of runs a cell; widths shared out of the text's.</summary>
    static void Cells(List<List<Run>[]> rows, float[] shares, int headerRows, double border, double padding = 4,
                      ParagraphAlignment alignment = ParagraphAlignment.Left)
    {
        var total = shares.Sum();
        var format = new TableFormat
        {
            Id = ++_table,
            RowCount = rows.Count,
            ColumnCount = shares.Length,
            ColumnWidths = shares.Select(s => TextWidth * s / total).ToList(),
            BorderWidth = border,
            BorderColor = border > 0 ? Rule : "#FFFFFF",
            CellPadding = padding,
            HeaderRows = headerRows,
            HeaderShading = Accent,
        };
        for (var r = 0; r < rows.Count; r++)
            for (var c = 0; c < shares.Length; c++)
            {
                // An empty cell takes the table's lettering, or its row stands taller than the rest.
                var runs = c < rows[r].Length && rows[r][c].Count > 0 ? rows[r][c] : new List<Run> { new(" ", Text with { FontSize = 9 }) };
                Add(runs, ParagraphFormat.Default with
                {
                    Table = format,
                    Cell = new TableCellRef { Row = r, Column = c },
                    SpaceAfter = 0,
                    Alignment = alignment,
                    LineSpacing = 1.0,
                });
            }
        _breakNext = false;
        // A paragraph after, so the next table is a table of its own and text clears this one.
        Add(Array.Empty<Run>(), Plain with { SpaceAfter = 2, LineSpacing = 0.5 });
    }

    // ========================================
    // FIGURES
    // ========================================

    /// <summary>A screenshot as a picture <paramref name="width"/> points wide; null when it is missing.</summary>
    static Run? Picture(string shot, double width)
    {
        var path = Path.Combine(_shots, shot + ".png");
        if (!File.Exists(path)) { Problems.Add($"missing screenshot {shot}"); return null; }
        var bytes = File.ReadAllBytes(path);
        // The PNG's size, from its header: width and height, big-endian, at 16 and 20.
        int Word(int at) => (bytes[at] << 24) | (bytes[at + 1] << 16) | (bytes[at + 2] << 8) | bytes[at + 3];
        var (pw, ph) = (Word(16), Word(20));
        return Run.ForImage(new ImageContent
        {
            Data = Convert.ToBase64String(bytes),
            Format = "png",
            PixelWidth = pw,
            PixelHeight = ph,
            Width = width,
            Height = width * ph / pw,
            AltText = shot,
        }, Text);
    }

    /// <summary>A screenshot and its numbered caption, in a borderless table so they stay together.</summary>
    static void Figure(string shot, string caption, float share)
    {
        if (Picture(shot, TextWidth * share - 2) is not { } picture) return;
        var number = $"{_chapterNumber}.{++_figure}";
        var below = new List<Run>();
        if (caption.Length > 0)
        {
            below.Add(new Run($"Figure {number}  ", Text with { FontSize = 8.5, Bold = true, Foreground = Accent }));
            below.Add(new Run(caption, Text with { FontSize = 8.5, Italic = true, Foreground = Muted }));
        }
        var format = new TableFormat
        {
            Id = ++_table, RowCount = 1, ColumnCount = 1, ColumnWidths = new[] { TextWidth },
            BorderWidth = 0, BorderColor = "#FFFFFF", CellPadding = 0,
        };
        var cell = new TableCellRef { Row = 0, Column = 0 };
        Add(new[] { picture }, ParagraphFormat.Default with { Table = format, Cell = cell, Alignment = ParagraphAlignment.Center, SpaceBefore = 4, SpaceAfter = 3 });
        if (below.Count > 0)
            Add(below, ParagraphFormat.Default with { Table = format, Cell = cell, Alignment = ParagraphAlignment.Center, SpaceAfter = 8 });
        Add(Array.Empty<Run>(), Plain with { SpaceAfter = 2, LineSpacing = 0.5 });
    }

    // ========================================
    // TABLES MADE FROM THE APP
    // ========================================

    static void RenderDirective(Directive d)
    {
        switch (d.Name)
        {
            case "pagebreak":
                _breakNext = true;
                break;

            case "functionkeys":
            {
                var layers = new[] { FunctionKeyLayer.Plain, FunctionKeyLayer.Shift, FunctionKeyLayer.Ctrl, FunctionKeyLayer.Alt };
                var rows = Enumerable.Range(1, 10).Select(n =>
                    new[] { $"**F{n}**" }.Concat(layers.Select(l => FunctionKeyMap.Find(n, l) is { } b ? Describe(b.Command) : "")).ToList()).ToList();
                Grid(new[] { "Key", "Alone", "With Shift", "With Ctrl", "With Alt" }, rows, new[] { 5f, 12, 12, 12, 12 });
                break;
            }

            case "wordstar":
            {
                var rows = WordStarKeys.Reference().OrderBy(r => r.Keys.Length > 2).ThenBy(r => r.Keys)
                    .Select(r => new List<string> { $"`{r.Keys}`", r.What }).ToList();
                Grid(new[] { "Keys", "What it does" }, rows, new[] { 8f, 40 });
                break;
            }

            case "emacs":
            {
                var rows = KeyboardHelpWindow.EmacsReference.Select(r => new List<string> { $"`{r.Keys}`", r.What }).ToList();
                Grid(new[] { "Keys", "What it does" }, rows, new[] { 10f, 40 });
                break;
            }

            case "menus":
                Menus();
                break;

            case "structures":
            {
                var head = Text with { FontSize = 9, Bold = true, Foreground = "#FFFFFF" };
                var rows = new List<List<Run>[]> { new[] { new List<Run> { new("Looks like", head) }, new List<Run> { new("Type this", head) }, new List<Run> { new("What it is", head) } } };
                foreach (var s in EquationWindow.Structures)
                    rows.Add(new[]
                    {
                        new List<Run> { Run.ForEquation(new EquationContent { Latex = s.Latex }, Text with { FontSize = 11 }) },
                        new List<Run> { new(s.Latex, Text with { FontFamily = Mono, FontSize = 8 }) },
                        new List<Run> { new(s.Tip, Text with { FontSize = 9 }) },
                    });
                Cells(rows, new[] { 14f, 26, 16 }, headerRows: 1, border: 0.5, padding: 5);
                break;
            }

            case "symbols":
            {
                const int across = 4;
                var symbols = EquationWindow.Symbols.ToList();
                var rows = new List<List<Run>[]>();
                for (var i = 0; i < symbols.Count; i += across)
                    rows.Add(Enumerable.Range(i, across).SelectMany(k => k < symbols.Count
                        ? new[] { new List<Run> { new(symbols[k].Label, Text with { FontSize = 10.5, FontFamily = "Cambria Math" }) }, new List<Run> { new(symbols[k].Latex, Text with { FontFamily = Mono, FontSize = 8 }) } }
                        : new[] { new List<Run>(), new List<Run>() }).ToArray());
                Cells(rows, Enumerable.Range(0, across).SelectMany(_ => new[] { 4f, 16 }).ToArray(), headerRows: 0, border: 0.5, padding: 3);
                break;
            }

            case "gallery":
            {
                var items = d.Argument.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(s => s.Split('|', 2)).Select(p => (Shot: p[0].Trim(), Caption: p.Length > 1 ? p[1].Trim() : "")).ToList();
                var rows = new List<List<Run>[]>();
                for (var i = 0; i < items.Count; i += 2)
                {
                    // Each picture and its caption a row of their own, in pairs: a row is kept on one page.
                    var pair = items.Skip(i).Take(2).ToList();
                    rows.Add(pair.Select(p => Picture(p.Shot, TextWidth / 2 - 12) is { } pic ? new List<Run> { pic } : new List<Run>()).Append(new List<Run>()).Take(2).ToArray());
                    rows.Add(pair.Select(p => new List<Run> { new(p.Caption, Text with { FontSize = 8.5, Italic = true, Foreground = Muted }) }).Append(new List<Run>()).Take(2).ToArray());
                }
                Cells(rows, new[] { 1f, 1 }, headerRows: 0, border: 0, padding: 4, alignment: ParagraphAlignment.Center);
                break;
            }

            default:
                Problems.Add($"unknown directive @{d.Name}");
                break;
        }
    }

    /// <summary>What a function-key command does, in a few words.</summary>
    static string Describe(AppCommand command) => command switch
    {
        AppCommand.Help => "Keyboard reference",
        AppCommand.Save => "Save",
        AppCommand.SaveAs => "Save As",
        AppCommand.Open => "Open",
        AppCommand.New => "New document",
        AppCommand.Exit => "Exit",
        AppCommand.FindNext => "Find next",
        AppCommand.FindPrevious => "Find previous",
        AppCommand.Find => "Find",
        AppCommand.Replace => "Replace",
        AppCommand.GoTo => "Go To",
        AppCommand.PrintPreview => "Print Preview",
        AppCommand.Print => "Print",
        AppCommand.PageSetup => "Page Setup",
        AppCommand.HeaderFooter => "Header and Footer",
        AppCommand.FitPage => "Fit page",
        AppCommand.FitWidth => "Fit width",
        AppCommand.ZoomReset => "Zoom 100%",
        AppCommand.CycleView => "Next view",
        AppCommand.CycleTheme => "Next theme",
        AppCommand.CycleKeyboard => "Next keymap",
        AppCommand.ToggleToolbar => "Toolbar on/off",
        AppCommand.ToggleSpelling => "Spelling on/off",
        AppCommand.WordCount => "Word count",
        AppCommand.InsertTable => "Insert table",
        AppCommand.InsertPicture => "Insert picture",
        AppCommand.MergeCells => "Merge cells",
        AppCommand.SplitCells => "Split cells",
        AppCommand.Menu => "Menu bar",
        _ => command.ToString(),
    };

    // ========================================
    // THE MENUS, FROM THE WINDOW'S OWN DEFINITION
    // ========================================

    static void Menus()
    {
        XNamespace av = "https://github.com/avaloniaui";
        var xaml = XDocument.Load(_menuXaml);
        var menu = xaml.Descendants(av + "Menu").First(m => (string?)m.Attribute("Name") == "MainMenu");

        foreach (var top in menu.Elements(av + "MenuItem"))
        {
            var title = Clean((string?)top.Attribute("Header") ?? "");
            var rows = new List<List<string>>();
            Walk(top, "", rows);
            if (title == "Window")
                rows = new()
                {
                    new() { "Next Document", "[[Ctrl+Tab]]" },
                    new() { "Previous Document", "[[Ctrl+Shift+Tab]]" },
                    new() { "Close Document", "[[Ctrl+W]]" },
                    new() { "Move to New Window", "" },
                    new() { "1, 2, 3 …", "Each open document; the front one is ticked" },
                };
            if (title == "File") rows.Insert(rows.FindIndex(r => r[0] == "Recent Files") + 1, new() { "  (the last ten files)", "" });

            // A heading of its own, so it keeps with its table and is bookmarked in the PDF.
            var style = _styles.Get("Heading 3");
            Add(new[] { new Run(title, style.Character with { Foreground = AccentDark }) },
                StyleSheet.ApplyTo(ParagraphFormat.Default, style) with { SpaceBefore = 8, SpaceAfter = 3 });
            Grid(new[] { "Command", "Shortcut" }, rows, new[] { 30f, 18 });
        }

        void Walk(XElement parent, string path, List<List<string>> rows)
        {
            foreach (var item in parent.Elements(av + "MenuItem"))
            {
                var header = Clean((string?)item.Attribute("Header") ?? "");
                var gesture = Gesture((string?)item.Attribute("InputGesture"));
                if (header.Length == 0) continue;
                if (item.Elements(av + "MenuItem").Any())
                {
                    rows.Add(new() { $"**{path}{header}** ▸", "" });
                    Walk(item, path + header + " ▸ ", rows);
                }
                else rows.Add(new() { path + header, gesture.Length > 0 ? $"[[{gesture}]]" : "" });
            }
        }
    }

    static string Clean(string header) =>
        header.Replace("_", "").TrimStart('●', '✓', ' ').Trim();

    static string Gesture(string? gesture) => gesture == null ? "" :
        gesture.Replace("OemPlus", "=").Replace("OemMinus", "-").Replace("Add", "Keypad +").Replace("D0", "0").Replace("D1", "1").Replace("D2", "2").Replace("D3", "3");

    // ========================================
    // KEEPING HEADINGS WITH WHAT FOLLOWS
    // ========================================

    /// <summary>
    /// Lays the manual out and starts a new page at each section or topic
    /// heading that falls too near a page's foot to have its text after it,
    /// as Word's "keep with next" would; again until none does.
    /// </summary>
    public static int KeepHeadingsWithText(TextDocument document)
    {
        var moved = 0;
        var foot = Page.PageHeight - Page.MarginBottom;
        while (moved < 100)
        {
            var editor = new DocumentEditor { Document = document };
            editor.PrepareForPrint(PageSetup.PointsPerInch);
            var late = editor.HeadingPlaces()
                .Where(p => p.Heading.Level >= 2 && document.Paragraphs[p.Heading.Paragraph].Format.BreakBefore == BreakKind.None)
                .Where(p => p.Top > foot - (p.Heading.Level == 2 ? 110 : 80))
                .Select(p => p.Heading.Paragraph).FirstOrDefault(-1);
            if (late < 0) break;

            // The first only: moving it moves everything after it, so the rest are measured again.
            document.MapParagraphFormat(document.StartOfParagraph(late), 0, f => f with { BreakBefore = BreakKind.Page });
            moved++;
        }
        return moved;
    }
}
