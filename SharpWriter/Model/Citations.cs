using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SharpWriter.Model;

/// <summary>The kinds of source #Writer knows, as Word's Create Source names them (Phase 58).</summary>
public enum SourceType
{
    Book,
    BookSection,
    JournalArticle,
    ArticleInAPeriodical,
    ConferenceProceedings,
    Report,
    InternetSite,
}

/// <summary>Word's bibliography styles, every one Word ships but GOST and SIST02 (Phase 58).</summary>
public enum CitationStyle
{
    Apa,
    Chicago,
    Gb7714,
    Harvard,
    Ieee,
    Iso690,
    Iso690Numerical,
    Mla,
    Turabian,
}

/// <summary>A person, as Word's sources name them: last name, first, middle.</summary>
public sealed record Person(string Last, string First = "", string Middle = "")
{
    public override string ToString() => string.Join(" ", new[] { First, Middle, Last }.Where(s => s.Length > 0));
}

/// <summary>
/// A source, as Word's Create Source keeps one: its tag (what citations name
/// it by), its kind, its authors (people, or a body such as a society), its
/// editors, and the details its kind has.
/// </summary>
public sealed record Source
{
    public string Tag { get; init; } = "";
    public SourceType Type { get; init; }
    public IReadOnlyList<Person> Authors { get; init; } = Array.Empty<Person>();

    /// <summary>A body as author (a society, a department), in place of people.</summary>
    public string Corporate { get; init; } = "";
    public IReadOnlyList<Person> Editors { get; init; } = Array.Empty<Person>();
    public string Title { get; init; } = "";
    public string Year { get; init; } = "";
    public string Month { get; init; } = "";
    public string Day { get; init; } = "";
    public string City { get; init; } = "";
    public string Publisher { get; init; } = "";
    public string JournalName { get; init; } = "";
    public string PeriodicalTitle { get; init; } = "";
    public string Volume { get; init; } = "";
    public string Issue { get; init; } = "";
    public string Pages { get; init; } = "";
    public string BookTitle { get; init; } = "";
    public string ConferenceName { get; init; } = "";
    public string InternetSiteTitle { get; init; } = "";
    public string Url { get; init; } = "";
    public string YearAccessed { get; init; } = "";
    public string MonthAccessed { get; init; } = "";
    public string DayAccessed { get; init; } = "";
    public string Edition { get; init; } = "";

    public bool HasAuthor => Authors.Count > 0 || Corporate.Length > 0;

    public override string ToString() => $"{Tag}: {Title}";
}

/// <summary>A citation in the text (Word's CITATION field): its source's tag, the pages cited, if any, and what Word last showed for it (kept for a source the document lacks).</summary>
public sealed record CitationContent(string Tag, string Pages = "", string? LastShown = null);

/// <summary>A bibliography (Word's BIBLIOGRAPHY field): every source of the document, in its style; the heading is the paragraph's own.</summary>
public sealed record BibliographyContent
{
    /// <summary>For a document whose sources are none yet, what it shows.</summary>
    public const string Empty = "There are no sources in the current document.";
}

/// <summary>One stretch of a formatted citation or entry: its words, and whether in italics.</summary>
public readonly record struct Styled(string Text, bool Italic);

/// <summary>
/// Citations and bibliographies as Word formats them, style by style: every
/// rule here is one Word showed for the same sources (FEATURES.md, Phase 58) —
/// how many authors are named before "et al.", how a source with no author or
/// no date is written, a repeated author's dash, a title to tell one author's
/// two works of a year apart, and each kind's order of details.
/// </summary>
public static class Citations
{
    /// <summary>Each style's name as Word's References tab shows it, and its Word field name (BibliographyStyle).</summary>
    public static string NameOf(CitationStyle style) => style switch
    {
        CitationStyle.Apa => "APA Sixth Edition",
        CitationStyle.Chicago => "Chicago Sixteenth Edition",
        CitationStyle.Gb7714 => "GB7714 2005",
        CitationStyle.Harvard => "Harvard - Anglia 2008",
        CitationStyle.Ieee => "IEEE 2006",
        CitationStyle.Iso690 => "ISO 690 - First Element and Date",
        CitationStyle.Iso690Numerical => "ISO 690 - Numerical Reference",
        CitationStyle.Mla => "MLA Seventh Edition",
        _ => "Turabian Sixth Edition",
    };

    /// <summary>Word's name for the style in its files (b:Sources StyleName, Bibliography.BibliographyStyle).</summary>
    public static string WordName(CitationStyle style) => style switch
    {
        CitationStyle.Apa => "APA",
        CitationStyle.Chicago => "Chicago",
        CitationStyle.Gb7714 => "GB7714",
        CitationStyle.Harvard => "Harvard - Anglia",
        CitationStyle.Ieee => "IEEE",
        CitationStyle.Iso690 => "ISO 690 - First Element and Date",
        CitationStyle.Iso690Numerical => "ISO 690 - Numerical Reference",
        CitationStyle.Mla => "MLA",
        _ => "Turabian",
    };

    /// <summary>Word's style file, as its sources part names it (SelectedStyle).</summary>
    public static string WordFile(CitationStyle style) => style switch
    {
        CitationStyle.Apa => @"\APASixthEditionOfficeOnline.xsl",
        CitationStyle.Chicago => @"\CHICAGO.XSL",
        CitationStyle.Gb7714 => @"\GB.XSL",
        CitationStyle.Harvard => @"\HarvardAnglia2008OfficeOnline.xsl",
        CitationStyle.Ieee => @"\IEEE2006OfficeOnline.xsl",
        CitationStyle.Iso690 => @"\ISO690.XSL",
        CitationStyle.Iso690Numerical => @"\ISO690Nmerical.XSL",
        CitationStyle.Mla => @"\MLASeventhEditionOfficeOnline.xsl",
        _ => @"\TURABIAN.XSL",
    };

    /// <summary>A style from Word's name for it, or its file's; null when it is none #Writer has.</summary>
    public static CitationStyle? FromWord(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        foreach (var style in Enum.GetValues<CitationStyle>())
            if (name.Equals(WordName(style), StringComparison.OrdinalIgnoreCase) || name.Equals(WordFile(style), StringComparison.OrdinalIgnoreCase) ||
                name.TrimStart('\\').Equals(WordFile(style).TrimStart('\\'), StringComparison.OrdinalIgnoreCase) || name.Equals(NameOf(style), StringComparison.OrdinalIgnoreCase))
                return style;
        return null;
    }

    /// <summary>Whether the style numbers its sources, in the order they are first cited.</summary>
    public static bool IsNumbered(CitationStyle style) => style is CitationStyle.Ieee or CitationStyle.Iso690Numerical;

    /// <summary>A tag Word would give a source: the first author's first three letters and the year's last two ("Smi19"), made unique.</summary>
    public static string NewTag(Source source, IEnumerable<string> taken)
    {
        var name = source.Authors.Count > 0 ? source.Authors[0].Last : source.Corporate.Length > 0 ? source.Corporate : source.Title;
        var letters = new string(name.Where(char.IsLetterOrDigit).Take(3).ToArray());
        if (letters.Length == 0) letters = "Src";
        var tag = letters + (source.Year.Length >= 2 ? source.Year[^2..] : "");
        var used = new HashSet<string>(taken, StringComparer.OrdinalIgnoreCase);
        var unique = tag;
        for (var n = 1; used.Contains(unique); n++) unique = tag + n;
        return unique;
    }

    /// <summary>What Word shows for a citation whose source the document lacks.</summary>
    public const string InvalidSource = "Invalid source specified.";

    /// <summary>The tags cited in the body, in order, each as often as cited.</summary>
    public static IEnumerable<string> CitedInOrder(TextDocument document) =>
        document.Paragraphs.SelectMany(p => p.Runs).Where(r => r.Citation != null).Select(r => r.Citation!.Tag);

    /// <summary>The source a tag names in the document, if it has one.</summary>
    public static Source? Find(TextDocument document, string tag) =>
        document.Sources.FirstOrDefault(s => s.Tag.Equals(tag, StringComparison.OrdinalIgnoreCase));

    /// <summary>A citation as it shows in the document, in the document's style.</summary>
    public static string Shown(TextDocument document, CitationContent citation) =>
        Shown(document, citation, IsNumbered(document.CitationStyle) ? Numbers(document.Sources, CitedInOrder(document)) : null);

    /// <summary>The same, with the numbers already worked out (for a document of many citations).</summary>
    public static string Shown(TextDocument document, CitationContent citation, IReadOnlyDictionary<string, int>? numbers)
    {
        if (Find(document, citation.Tag) is not { } source) return citation.LastShown ?? InvalidSource;
        var n = numbers != null && numbers.TryGetValue(source.Tag, out var k) ? k : 0;
        return Cite(source, document.CitationStyle, citation.Pages, n, document.Sources);
    }

    /// <summary>The document's bibliography, entry by entry; one plain entry saying so when it has no sources.</summary>
    public static IReadOnlyList<IReadOnlyList<Styled>> Entries(TextDocument document) =>
        document.Sources.Count == 0
            ? new[] { (IReadOnlyList<Styled>)new[] { new Styled(BibliographyContent.Empty, false) } }
            : Bibliography(document.Sources, document.CitationStyle, CitedInOrder(document));

    /// <summary>Word's field for a citation: CITATION, the tag, the language, and the pages (\p) if any.</summary>
    public static string FieldInstruction(CitationContent citation) =>
        "CITATION " + citation.Tag + @" \l 1033" + (citation.Pages.Length > 0 ? @" \p " + (citation.Pages.Contains(' ') ? "\"" + citation.Pages + "\"" : citation.Pages) : "") + " ";

    /// <summary>Word's field for a bibliography.</summary>
    public const string BibliographyInstruction = "BIBLIOGRAPHY";

    /// <summary>A citation from Word's field (its first source; \m adds more, which #Writer cites as Word's first); null for any other field.</summary>
    public static CitationContent? FromField(string? instruction)
    {
        var words = FieldWords(instruction);
        if (words.Count < 2 || !words[0].Equals("CITATION", StringComparison.OrdinalIgnoreCase) || words[1].StartsWith('\\')) return null;
        var pages = "";
        for (var i = 2; i < words.Count - 1; i++)
            if (words[i].Equals(@"\p", StringComparison.OrdinalIgnoreCase)) pages = words[i + 1];
        return new CitationContent(words[1], pages);
    }

    /// <summary>Whether a field is Word's bibliography.</summary>
    public static bool IsBibliographyField(string? instruction) =>
        FieldWords(instruction) is { Count: > 0 } words && words[0].Equals("BIBLIOGRAPHY", StringComparison.OrdinalIgnoreCase);

    /// <summary>A field's words, a quoted one as one.</summary>
    private static List<string> FieldWords(string? instruction)
    {
        var words = new List<string>();
        if (instruction == null) return words;
        var i = 0;
        while (i < instruction.Length)
        {
            if (char.IsWhiteSpace(instruction[i])) { i++; continue; }
            if (instruction[i] == '"')
            {
                var end = instruction.IndexOf('"', i + 1);
                if (end < 0) end = instruction.Length;
                words.Add(instruction[(i + 1)..end]);
                i = end + 1;
                continue;
            }
            var start = i;
            while (i < instruction.Length && !char.IsWhiteSpace(instruction[i])) i++;
            words.Add(instruction[start..i]);
        }
        return words;
    }

    // ---- names ------------------------------------------------------------

    private static string Initials(Person p) =>
        string.Join(" ", new[] { p.First, p.Middle }.Where(s => s.Length > 0).Select(s => s.EndsWith('.') ? s : s[..1] + "."));

    private static string LastInitials(Person p) => Initials(p) is { Length: > 0 } i ? p.Last + ", " + i : p.Last;
    private static string InitialsLast(Person p) => Initials(p) is { Length: > 0 } i ? i + " " + p.Last : p.Last;
    private static string LastFirst(Person p) => string.Join(" ", new[] { p.First, p.Middle }.Where(s => s.Length > 0)) is { Length: > 0 } f ? p.Last + ", " + f : p.Last;
    private static string FirstLast(Person p) => p.ToString();

    /// <summary>"A, B, and C" with a separator before the last (and whether a comma comes before it with three or more).</summary>
    private static string Join(IReadOnlyList<string> names, string last, bool serial)
    {
        if (names.Count == 1) return names[0];
        if (names.Count == 2) return names[0] + last + names[1];
        return string.Join(", ", names.Take(names.Count - 1)) + (serial ? "," : "") + last + names[^1];
    }

    /// <summary>The authors as the bibliography names them, by the style's rules for how many before "et al.".</summary>
    private static string BibliographyAuthors(Source s, CitationStyle style)
    {
        if (s.Authors.Count == 0) return s.Corporate;
        var a = s.Authors;
        var n = a.Count;
        switch (style)
        {
            case CitationStyle.Apa:
                if (n >= 8) return string.Join(", ", a.Take(6).Select(LastInitials)) + ", . . . " + LastInitials(a[^1]);
                return n == 2 ? LastInitials(a[0]) + ", & " + LastInitials(a[1]) : Join(a.Select(LastInitials).ToList(), " & ", serial: true);
            case CitationStyle.Harvard:
                if (n >= 5) return LastInitials(a[0]) + " et al.";
                return Join(a.Select(LastInitials).ToList(), " & ", serial: false);
            case CitationStyle.Chicago or CitationStyle.Turabian:
                if ((style == CitationStyle.Turabian && n >= 7) || n > 10) return LastFirst(a[0]) + ", et al.";
                var chicago = a.Select((p, i) => i == 0 ? LastFirst(p) : FirstLast(p)).ToList();
                return n == 2 ? chicago[0] + ", and " + chicago[1] : Join(chicago, " and ", serial: true);
            case CitationStyle.Mla:
                if (n >= 4) return LastFirst(a[0]) + ", et al.";
                return Join(a.Select((p, i) => i == 0 ? LastFirst(p) : FirstLast(p)).ToList(), " and ", serial: false);
            case CitationStyle.Ieee:
                return Join(a.Select(InitialsLast).ToList(), " and ", serial: false);
            default:   // GB7714 and ISO 690
                if (n >= 4) return LastFirst(a[0]) + ", et al.";
                return Join(a.Select(LastFirst).ToList(), " and ", serial: false);
        }
    }

    /// <summary>The authors as a citation in the text names them.</summary>
    private static string CitationAuthors(Source s, CitationStyle style)
    {
        if (s.Authors.Count == 0) return s.Corporate;
        var last = s.Authors.Select(p => p.Last).ToList();
        var n = last.Count;
        return style switch
        {
            CitationStyle.Apa => n >= 6 ? last[0] + ", et al." : n == 2 ? last[0] + " & " + last[1] : Join(last, " & ", serial: true),
            CitationStyle.Chicago or CitationStyle.Turabian => n >= 4 ? last[0] + ", et al." : Join(last, " and ", serial: false),
            CitationStyle.Mla => Join(last.Take(3).ToList(), " and ", serial: false),
            CitationStyle.Harvard => n >= 3 ? last[0] + ", et al." : Join(last, " & ", serial: false),
            _ => n >= 2 ? last[0] + ", et al." : last[0],
        };
    }

    private static string Dot(string text) => text.EndsWith('.') ? text : text + ".";

    // ---- citations ----------------------------------------------------------

    /// <summary>
    /// A citation as it shows in the text. <paramref name="number"/> is its
    /// source's place in a numbered style's order; <paramref name="sources"/>
    /// are the document's, to tell apart two works the style would otherwise
    /// cite alike.
    /// </summary>
    public static string Cite(Source s, CitationStyle style, string pages, int number, IReadOnlyList<Source> sources)
    {
        var author = CitationAuthors(s, style);
        var p = pages.Trim();
        // Two works the style cites alike: their titles tell them apart (APA, Chicago and Turabian a year's; MLA an author's).
        bool Alike(Source o) => o.Tag != s.Tag && CitationAuthors(o, style) == author && author.Length > 0 &&
                                (style == CitationStyle.Mla || o.Year == s.Year);
        var titled = style is CitationStyle.Apa or CitationStyle.Chicago or CitationStyle.Turabian or CitationStyle.Mla && sources.Any(Alike);
        switch (style)
        {
            case CitationStyle.Ieee: return "[" + number + (p.Length > 0 ? ", p. " + p : "") + "]";
            case CitationStyle.Iso690Numerical: return "(" + number + (p.Length > 0 ? " p. " + p : "") + ")";
            case CitationStyle.Apa:
            {
                var parts = new List<string>();
                parts.Add(author.Length > 0 ? author : s.Title);
                if (titled) parts.Add(s.Title);
                if (s.Year.Length > 0) parts.Add(s.Year);
                if (p.Length > 0) parts.Add("p. " + p);
                return "(" + string.Join(", ", parts) + ")";
            }
            case CitationStyle.Chicago or CitationStyle.Turabian:
            {
                var who = (author.Length > 0 ? author : s.Title) + (titled ? ", " + s.Title : "");
                return "(" + who + " " + (s.Year.Length > 0 ? s.Year : "n.d.") + (p.Length > 0 ? ", " + p : "") + ")";
            }
            case CitationStyle.Mla:
            {
                var who = (author.Length > 0 ? author : s.Title) + (titled ? ", " + s.Title : "");
                return "(" + who + (p.Length > 0 ? " " + p : "") + ")";
            }
            case CitationStyle.Harvard:
                return "(" + (author.Length > 0 ? author : "Anon.") + ", " + (s.Year.Length > 0 ? s.Year : "n.d.") + (p.Length > 0 ? ", p. " + p : "") + ")";
            default:
            {
                // GB7714 and ISO 690: the entry's first element, which for an article or a paper is its title.
                var first = s.Type is SourceType.JournalArticle or SourceType.ConferenceProceedings ? s.Title : author;
                var parts = new[] { first, s.Year }.Where(x => x.Length > 0).ToList();
                return "(" + string.Join(", ", parts) + (p.Length > 0 ? " p. " + p : "") + ")";
            }
        }
    }

    /// <summary>The numbers a numbered style gives the sources: by first citation, then the rest in the list's order.</summary>
    public static Dictionary<string, int> Numbers(IReadOnlyList<Source> sources, IEnumerable<string> citedInOrder)
    {
        var numbers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in citedInOrder.Concat(sources.Select(s => s.Tag)))
            if (!numbers.ContainsKey(tag) && sources.Any(s => s.Tag.Equals(tag, StringComparison.OrdinalIgnoreCase))) numbers[tag] = numbers.Count + 1;
        return numbers;
    }

    // ---- the bibliography ---------------------------------------------------

    /// <summary>
    /// The bibliography: every source, in the style's order (by author, or by
    /// number), each its stretches of words and italics; a numbered style's
    /// entries start with their number ("[1]\t" or "1. ").
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<Styled>> Bibliography(IReadOnlyList<Source> sources, CitationStyle style, IEnumerable<string> citedInOrder)
    {
        IEnumerable<Source> ordered;
        if (IsNumbered(style))
        {
            var numbers = Numbers(sources, citedInOrder);
            ordered = sources.OrderBy(s => numbers.TryGetValue(s.Tag, out var n) ? n : int.MaxValue);
        }
        else
            ordered = sources.OrderBy(s => SortKey(s, style), StringComparer.CurrentCultureIgnoreCase)
                             .ThenBy(s => s.Year, StringComparer.Ordinal).ThenBy(s => s.Title, StringComparer.CurrentCultureIgnoreCase);
        var entries = new List<IReadOnlyList<Styled>>();
        string? previousAuthor = null;
        var k = 0;
        foreach (var source in ordered)
        {
            k++;
            var author = BibliographyAuthors(source, style);
            // A repeated author is a dash, in the styles that do so.
            var dash = style is CitationStyle.Chicago or CitationStyle.Turabian or CitationStyle.Mla or CitationStyle.Gb7714 or CitationStyle.Iso690 or CitationStyle.Iso690Numerical &&
                       author.Length > 0 && author == previousAuthor;
            previousAuthor = author;
            var entry = Entry(source, style, dash ? "—" : author);
            if (style == CitationStyle.Ieee) entry.Insert(0, new Styled("[" + k + "]\t", false));
            else if (style == CitationStyle.Iso690Numerical) entry.Insert(0, new Styled(k + ". ", false));
            entries.Add(Merge(entry));
        }
        return entries;
    }

    private static string SortKey(Source s, CitationStyle style)
    {
        var author = BibliographyAuthors(s, style);
        if ((style is CitationStyle.Gb7714 or CitationStyle.Iso690) && s.Type is SourceType.JournalArticle or SourceType.ConferenceProceedings) return s.Title;
        if (author.Length == 0 && style == CitationStyle.Harvard) return "Anon.";
        return author.Length > 0 ? author : s.Title;
    }

    /// <summary>Stretches of one kind run together: one italic span, one plain.</summary>
    private static List<Styled> Merge(List<Styled> parts)
    {
        var merged = new List<Styled>();
        foreach (var part in parts.Where(p => p.Text.Length > 0))
        {
            if (merged.Count > 0 && merged[^1].Italic == part.Italic) merged[^1] = new Styled(merged[^1].Text + part.Text, part.Italic);
            else merged.Add(part);
        }
        return merged;
    }

    /// <summary>An entry as plain text with its italics between asterisks, as the checks against Word compare them.</summary>
    public static string Marked(IReadOnlyList<Styled> entry) => string.Concat(entry.Select(p => p.Italic ? "*" + p.Text + "*" : p.Text));

    /// <summary>An entry in Markdown: its italics between asterisks, any space at their edges outside them.</summary>
    public static string Markdown(IReadOnlyList<Styled> entry, Func<string, string> escape) => string.Concat(entry.Select(p =>
    {
        var text = escape(p.Text).Replace("\t", " ");
        if (!p.Italic || text.Trim().Length == 0) return text;
        var core = text.Trim();
        return text[..(text.Length - text.TrimStart().Length)] + "*" + core + "*" + text[text.TrimEnd().Length..];
    }));

    /// <summary>An entry as plain text.</summary>
    public static string Plain(IReadOnlyList<Styled> entry) => string.Concat(entry.Select(p => p.Text));

    private sealed class Parts
    {
        public readonly List<Styled> List = new();
        public Parts T(string text) { if (text.Length > 0) List.Add(new Styled(text, false)); return this; }
        public Parts I(string text) { if (text.Length > 0) List.Add(new Styled(text, true)); return this; }
    }

    /// <summary>"City: Publisher" (or ": " in GB7714 and ISO 690's " : "), what there is of it.</summary>
    private static string Place(Source s, string colon = ": ") =>
        s.City.Length > 0 && s.Publisher.Length > 0 ? s.City + colon + s.Publisher : s.City + s.Publisher;

    private static string DayMonth(Source s) => string.Join(" ", new[] { s.Day, s.Month }.Where(x => x.Length > 0));
    private static string MonthDay(Source s) => string.Join(" ", new[] { s.Month, s.Day }.Where(x => x.Length > 0));
    private static string Editors(Source s, Func<Person, string> form, string last = " and ") => Join(s.Editors.Select(form).ToList(), last, serial: false);

    private static List<Styled> Entry(Source s, CitationStyle style, string author)
    {
        var e = new Parts();
        var y = s.Year;
        var t = s.Title;
        switch (style)
        {
            case CitationStyle.Apa:
            {
                var date = s.Type is SourceType.InternetSite or SourceType.ArticleInAPeriodical && MonthDay(s).Length > 0 ? (y.Length > 0 ? y : "n.d.") + ", " + MonthDay(s) : y.Length > 0 ? y : "n.d.";
                void Who() { if (author.Length > 0) e.T(author + (author.EndsWith('.') ? " " : ". ") + "(" + date + "). "); }
                switch (s.Type)
                {
                    case SourceType.JournalArticle:
                        Who(); e.T(t + ". ").I(s.JournalName + (s.Volume.Length > 0 ? ", " + s.Volume : ""));
                        e.T((s.Issue.Length > 0 ? "(" + s.Issue + ")" : "") + (s.Pages.Length > 0 ? ", " + s.Pages : "") + ".");
                        break;
                    case SourceType.BookSection:
                        Who(); e.T(t + ". In " + Editors(s, InitialsLast, " & ") + (s.Editors.Count > 0 ? (s.Editors.Count > 1 ? " (Eds.), " : " (Ed.), ") : ""));
                        e.I(s.BookTitle).T((s.Pages.Length > 0 ? " (pp. " + s.Pages + ")" : "") + ". " + Dot(Place(s)));
                        break;
                    case SourceType.ConferenceProceedings:
                        Who(); e.T(t + ". ").I(s.ConferenceName).T((s.Pages.Length > 0 ? " (pp. " + s.Pages + ")" : "") + ". " + Dot(Place(s)));
                        break;
                    case SourceType.InternetSite:
                        Who(); e.I(t).T(". Retrieved " + MonthDay(new Source { Month = s.MonthAccessed, Day = s.DayAccessed }) + (s.YearAccessed.Length > 0 ? ", " + s.YearAccessed : "") +
                                        ", from " + (s.InternetSiteTitle.Length > 0 ? s.InternetSiteTitle + ": " : "") + s.Url);
                        break;
                    case SourceType.ArticleInAPeriodical:
                        Who(); e.T(t + ". ").I(s.PeriodicalTitle).T((s.Pages.Length > 0 ? ", pp. " + s.Pages : "") + ".");
                        break;
                    default:
                        if (author.Length > 0) Who();
                        if (s.Edition.Length > 0) e.I(t).T(" (" + s.Edition + " ed.). ");
                        else e.I(t + ".").T(" ");
                        if (author.Length == 0) e.T("(" + date + "). ");
                        e.T(Dot(Place(s)));
                        break;
                }
                break;
            }
            case CitationStyle.Chicago:
            {
                var date = y.Length > 0 ? y : "n.d.";
                if (author.Length > 0) e.T(Dot(author) + " " + Dot(date) + " ");
                else e.T(Dot(date) + " ");
                switch (s.Type)
                {
                    case SourceType.JournalArticle:
                        e.T("\"" + t + ".\" ").I(s.JournalName).T(" " + s.Volume + (s.Issue.Length > 0 ? " (" + s.Issue + ")" : "") + (s.Pages.Length > 0 ? ": " + s.Pages : "") + ".");
                        break;
                    case SourceType.BookSection:
                        e.T("\"" + t + ".\" In ").I(s.BookTitle).T((s.Editors.Count > 0 ? ", edited by " + Editors(s, FirstLast) : "") + (s.Pages.Length > 0 ? ", " + s.Pages : "") + ". " + Dot(Place(s)));
                        break;
                    case SourceType.ConferenceProceedings:
                        e.T("\"" + t + ".\" ").I(Dot(s.ConferenceName)).T(" " + Dot(Place(s)) + (s.Pages.Length > 0 ? " " + s.Pages + "." : ""));
                        break;
                    case SourceType.InternetSite:
                        e.I(t + ".").T((MonthDay(s).Length > 0 ? " " + MonthDay(s) + "." : "") + " Accessed " + MonthDay(new Source { Month = s.MonthAccessed, Day = s.DayAccessed }) +
                                       (s.YearAccessed.Length > 0 ? ", " + s.YearAccessed : "") + ". " + Dot(s.Url));
                        break;
                    case SourceType.ArticleInAPeriodical:
                        e.T("\"" + t + ".\" ").I(s.PeriodicalTitle).T((MonthDay(s).Length > 0 ? ", " + MonthDay(s) : "") + (s.Pages.Length > 0 ? ": " + s.Pages : "") + ".");
                        break;
                    default:
                        e.I(t + ".").T((s.Edition.Length > 0 ? " " + s.Edition + "." : "") + " " + Dot(Place(s)));
                        break;
                }
                break;
            }
            case CitationStyle.Turabian:
            {
                var date = y.Length > 0 ? y : "n.d.";
                if (author.Length > 0) e.T(Dot(author) + " ");
                switch (s.Type)
                {
                    case SourceType.JournalArticle:
                        e.T("\"" + t + ".\" ").I(s.JournalName).T(" " + s.Volume + (s.Issue.Length > 0 ? ", no. " + s.Issue : "") + " (" + date + ")" + (s.Pages.Length > 0 ? ": " + s.Pages : "") + ".");
                        break;
                    case SourceType.BookSection:
                        e.T("\"" + t + ".\" In ").I(s.BookTitle).T((s.Editors.Count > 0 ? ", edited by " + Editors(s, FirstLast) : "") + (s.Pages.Length > 0 ? ", " + s.Pages : "") + ". " + Place(s) + ", " + Dot(date));
                        break;
                    case SourceType.ConferenceProceedings:
                        e.T("\"" + t + ".\" ").I(Dot(s.ConferenceName)).T(" " + Place(s) + ", " + Dot(date) + (s.Pages.Length > 0 ? " " + s.Pages + "." : ""));
                        break;
                    case SourceType.InternetSite:
                        e.I(t + ".").T(" " + (MonthDay(s).Length > 0 ? MonthDay(s) + ", " : "") + Dot(date) + " " + s.Url +
                                       " (accessed " + MonthDay(new Source { Month = s.MonthAccessed, Day = s.DayAccessed }) + (s.YearAccessed.Length > 0 ? ", " + s.YearAccessed : "") + ").");
                        break;
                    case SourceType.ArticleInAPeriodical:
                        e.T("\"" + t + ".\" ").I(s.PeriodicalTitle).T(", " + (MonthDay(s).Length > 0 ? MonthDay(s) + ", " : "") + date + (s.Pages.Length > 0 ? ": " + s.Pages : "") + ".");
                        break;
                    default:
                        e.I(t + ".").T((s.Edition.Length > 0 ? " " + s.Edition + "." : "") + " " + Place(s) + ", " + Dot(date));
                        break;
                }
                break;
            }
            case CitationStyle.Mla:
            {
                var date = y.Length > 0 ? y : "n.d.";
                if (author.Length > 0) e.T(Dot(author) + " ");
                switch (s.Type)
                {
                    case SourceType.JournalArticle:
                        e.T("\"" + t + ".\" ").I(s.JournalName).T(" " + s.Volume + (s.Issue.Length > 0 ? "." + s.Issue : "") + " (" + date + ")" + (s.Pages.Length > 0 ? ": " + s.Pages : "") + ".");
                        break;
                    case SourceType.BookSection:
                        e.T("\"" + t + ".\" ").I(s.BookTitle).T("." + (s.Editors.Count > 0 ? " Ed. " + Editors(s, FirstLast) + "." : "") + " " + Place(s) + ", " + Dot(date) + (s.Pages.Length > 0 ? " " + s.Pages + "." : ""));
                        break;
                    case SourceType.ConferenceProceedings:
                        e.T("\"" + t + ".\" ").I(s.ConferenceName).T(". " + Place(s) + ", " + Dot(date) + (s.Pages.Length > 0 ? " " + s.Pages + "." : ""));
                        break;
                    case SourceType.InternetSite:
                        e.I(t).T(". " + string.Join(" ", new[] { DayMonth(s), y }.Where(x => x.Length > 0)) + ". " +
                                 string.Join(" ", new[] { s.DayAccessed, s.MonthAccessed, s.YearAccessed }.Where(x => x.Length > 0)) + ". <" + s.Url + ">.");
                        break;
                    case SourceType.ArticleInAPeriodical:
                        e.T("\"" + t + ".\" ").I(s.PeriodicalTitle).T(" " + string.Join(" ", new[] { DayMonth(s), y }.Where(x => x.Length > 0)) + (s.Pages.Length > 0 ? ": " + s.Pages : "") + ".");
                        break;
                    default:
                        e.I(t).T("." + (s.Edition.Length > 0 ? " " + s.Edition + "." : "") + " " + Place(s) + ", " + Dot(date));
                        break;
                }
                break;
            }
            case CitationStyle.Harvard:
            {
                e.T((author.Length > 0 ? author : "Anon.") + ", " + Dot(y.Length > 0 ? y : "n.d.") + " ");
                switch (s.Type)
                {
                    case SourceType.JournalArticle:
                        e.T(t + ". ").I(s.JournalName + ", ").T((s.Issue.Length > 0 ? s.Volume + "(" + s.Issue + ")" : "Volume " + s.Volume) + (s.Pages.Length > 0 ? ", pp. " + s.Pages : "") + ".");
                        break;
                    case SourceType.BookSection:
                        e.T(t + ". In: " + (s.Editors.Count > 0 ? Editors(s, InitialsLast, " & ") + ", ed. " : "")).I(s.BookTitle + ". ").T(Place(s) + (s.Pages.Length > 0 ? ", pp. " + s.Pages : "") + ".");
                        break;
                    case SourceType.ConferenceProceedings:
                        e.I(t + ". ").T(string.Join(", ", new[] { s.City, s.Publisher }.Where(x => x.Length > 0)) + (s.Pages.Length > 0 ? ", pp. " + s.Pages : "") + ".");
                        break;
                    case SourceType.InternetSite:
                        e.I(t + ". ").T("[Online] Available at: " + s.Url + "[Accessed " + string.Join(" ", new[] { s.DayAccessed, s.MonthAccessed, s.YearAccessed }.Where(x => x.Length > 0)) + "].");
                        break;
                    case SourceType.ArticleInAPeriodical:
                        e.T(t + ". ").I(s.PeriodicalTitle).T((DayMonth(s).Length > 0 ? ", " + DayMonth(s) : "") + (s.Pages.Length > 0 ? ", pp. " + s.Pages : "") + ".");
                        break;
                    case SourceType.Report:
                        e.I(t + ", ").T(Dot(Place(s)));
                        break;
                    default:
                        e.I(t + ". ").T((s.Edition.Length > 0 ? s.Edition + " ed. " : "") + Dot(Place(s)));
                        break;
                }
                break;
            }
            case CitationStyle.Ieee:
            {
                var who = author.Length > 0 ? author + ", " : "";
                var year = y.Length > 0 ? ", " + y : "";
                switch (s.Type)
                {
                    case SourceType.JournalArticle:
                        e.T(who + "\"" + t + ",\" ").I(s.JournalName + ", ").T("vol. " + s.Volume + (s.Issue.Length > 0 ? ", no. " + s.Issue : "") + (s.Pages.Length > 0 ? ", pp. " + s.Pages : "") + year + ".");
                        break;
                    case SourceType.BookSection:
                        e.T(who + "\"" + t + ",\" in ").I(s.BookTitle).T((s.Editors.Count > 0 ? ", " + Editors(s, InitialsLast) + (s.Editors.Count > 1 ? ", Eds." : ", Ed.") : "") +
                                                                        ", " + string.Join(", ", new[] { s.City, s.Publisher }.Where(x => x.Length > 0)) + year + (s.Pages.Length > 0 ? ", pp. " + s.Pages : "") + ".");
                        break;
                    case SourceType.ConferenceProceedings:
                        e.T(who + "\"" + t + ",\" in ").I(s.ConferenceName).T((s.City.Length > 0 ? ", " + s.City : "") + year + ".");
                        break;
                    case SourceType.InternetSite:
                        e.T(who + "\"" + t + ",\" " + string.Join(" ", new[] { DayMonth(s), y }.Where(x => x.Length > 0)) + ". [Online]. Available: " + s.Url + ". [Accessed " +
                            string.Join(" ", new[] { s.DayAccessed, s.MonthAccessed, s.YearAccessed }.Where(x => x.Length > 0)) + "].");
                        break;
                    case SourceType.Report:
                        e.T(who + "\"" + t + ",\" " + string.Join(", ", new[] { s.Publisher, s.City }.Where(x => x.Length > 0)) + year + ".");
                        break;
                    case SourceType.ArticleInAPeriodical:
                        e.T(who + "\"" + t + ",\" ").I(s.PeriodicalTitle + ", ").T((s.Pages.Length > 0 ? "pp. " + s.Pages + ", " : "") + string.Join(" ", new[] { DayMonth(s), y }.Where(x => x.Length > 0)) + ".");
                        break;
                    default:
                        e.T(who + t + ", " + (s.Edition.Length > 0 ? s.Edition + " ed., " : "") + Place(s) + year + ".");
                        break;
                }
                break;
            }
            default:
            {
                // GB7714 and ISO 690: the year after the first element (not in the numbered form), and again with the place.
                var numbered = style == CitationStyle.Iso690Numerical;
                var dated = !numbered && y.Length > 0 ? " " + y + "." : "";
                var place = Place(s, "\x00A0: ") + (y.Length > 0 ? ", " + y : "");
                var who = author.Length > 0 ? Dot(author) + dated + " " : (dated.Length > 0 ? dated.TrimStart() + " " : "");
                switch (s.Type)
                {
                    case SourceType.JournalArticle:
                        e.I(t + ". ").T(Dot(author) + dated + " " + (s.Issue.Length > 0 ? s.Issue + ", " : "") + (y.Length > 0 ? y + ", " : "") + s.JournalName +
                                        (s.Volume.Length > 0 ? ", Vol. " + s.Volume : "") + (s.Pages.Length > 0 ? ", pp. " + s.Pages : "") + ".");
                        break;
                    case SourceType.ConferenceProceedings:
                        e.I(t + ". ").T(Dot(author) + dated + " " + Dot(place) + (s.ConferenceName.Length > 0 ? " " + Dot(s.ConferenceName) : "") + (s.Pages.Length > 0 ? " pp. " + s.Pages + "." : ""));
                        break;
                    case SourceType.BookSection:
                        e.T(who + t + "." + (s.Editors.Count > 0 ? " [ed.] " + Editors(s, FirstLast) + "." : "") + " ").I(s.BookTitle + ". ").T(place + (s.Pages.Length > 0 ? ", pp. " + s.Pages : "") + ".");
                        break;
                    case SourceType.InternetSite:
                        e.T(who + t + ". ").I(s.InternetSiteTitle.Length > 0 ? s.InternetSiteTitle + ". " : "").T("[Online] " + (MonthDay(s).Length > 0 ? MonthDay(s) + ", " : "") + y + ". [Cited: " +
                            MonthDay(new Source { Month = s.MonthAccessed, Day = s.DayAccessed }) + (s.YearAccessed.Length > 0 ? ", " + s.YearAccessed : "") + ".] " + Dot(s.Url));
                        break;
                    case SourceType.ArticleInAPeriodical:
                        e.T(who + t + ". ").I(s.PeriodicalTitle + ". ").T((MonthDay(s).Length > 0 ? MonthDay(s) + ", " : "") + y + (s.Pages.Length > 0 ? ", pp. " + s.Pages : "") + ".");
                        break;
                    default:
                        e.T(who).I(t + ". ").T((s.Edition.Length > 0 ? s.Edition + ". " : "") + Dot(place));
                        break;
                }
                break;
            }
        }
        return e.List;
    }
}
