using System;
using System.Collections.Generic;
using System.Linq;

namespace SharpWriter.Model;

/// <summary>
/// The fields Word's Create Source asks for, kind by kind (Phase 58), for the
/// source dialogs on screen and on a text screen alike: each its label, how to
/// read and set it, and the kinds of source that have it.
/// </summary>
public static class SourceFields
{
    public sealed record Field(string Label, Func<Source, string> Get, Func<Source, string, Source> Set, IReadOnlyList<SourceType> Types)
    {
        public bool For(SourceType type) => Types.Contains(type);
    }

    private static readonly SourceType[] Every = Enum.GetValues<SourceType>();

    /// <summary>Word's names for the kinds, as its Type of Source list shows them.</summary>
    public static string TypeName(SourceType type) => type switch
    {
        SourceType.Book => "Book",
        SourceType.BookSection => "Book Section",
        SourceType.JournalArticle => "Journal Article",
        SourceType.ArticleInAPeriodical => "Article in a Periodical",
        SourceType.ConferenceProceedings => "Conference Proceedings",
        SourceType.Report => "Report",
        _ => "Web site",
    };

    /// <summary>People as Word's Author box writes them: "Last, First Middle", a semicolon between.</summary>
    public static string Names(IReadOnlyList<Person> people) =>
        string.Join("; ", people.Select(p => string.Join(" ", new[] { p.First, p.Middle }.Where(s => s.Length > 0)) is { Length: > 0 } given ? p.Last + ", " + given : p.Last));

    /// <summary>People from what was typed: "Last, First Middle" or "First Middle Last", a semicolon (or " and ") between.</summary>
    public static IReadOnlyList<Person> ParseNames(string text)
    {
        var people = new List<Person>();
        foreach (var raw in text.Replace(" and ", ";").Split(';'))
        {
            var name = raw.Trim();
            if (name.Length == 0) continue;
            string last, rest;
            var comma = name.IndexOf(',');
            if (comma >= 0) { last = name[..comma].Trim(); rest = name[(comma + 1)..].Trim(); }
            else
            {
                var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                last = words[^1];
                rest = string.Join(" ", words.Take(words.Length - 1));
            }
            var given = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            people.Add(new Person(last, given.FirstOrDefault() ?? "", string.Join(" ", given.Skip(1))));
        }
        return people;
    }

    private static Field F(string label, Func<Source, string> get, Func<Source, string, Source> set, params SourceType[] types) =>
        new(label, get, set, types.Length == 0 ? Every : types);

    /// <summary>Every field, in the dialog's order.</summary>
    public static readonly IReadOnlyList<Field> All = new[]
    {
        F("_Author", s => Names(s.Authors), (s, v) => s with { Authors = ParseNames(v) }),
        F("Co_rporate author", s => s.Corporate, (s, v) => s with { Corporate = v }),
        F("_Title", s => s.Title, (s, v) => s with { Title = v }),
        F("Book tit_le", s => s.BookTitle, (s, v) => s with { BookTitle = v }, SourceType.BookSection),
        F("_Journal name", s => s.JournalName, (s, v) => s with { JournalName = v }, SourceType.JournalArticle),
        F("_Periodical title", s => s.PeriodicalTitle, (s, v) => s with { PeriodicalTitle = v }, SourceType.ArticleInAPeriodical),
        F("Co_nference name", s => s.ConferenceName, (s, v) => s with { ConferenceName = v }, SourceType.ConferenceProceedings),
        F("_Name of web site", s => s.InternetSiteTitle, (s, v) => s with { InternetSiteTitle = v }, SourceType.InternetSite),
        F("_Editor", s => Names(s.Editors), (s, v) => s with { Editors = ParseNames(v) }, SourceType.BookSection),
        F("_Year", s => s.Year, (s, v) => s with { Year = v }),
        F("_Month", s => s.Month, (s, v) => s with { Month = v }, SourceType.ArticleInAPeriodical, SourceType.InternetSite),
        F("_Day", s => s.Day, (s, v) => s with { Day = v }, SourceType.ArticleInAPeriodical, SourceType.InternetSite),
        F("_City", s => s.City, (s, v) => s with { City = v }, SourceType.Book, SourceType.BookSection, SourceType.ConferenceProceedings, SourceType.Report),
        F("P_ublisher", s => s.Publisher, (s, v) => s with { Publisher = v }, SourceType.Book, SourceType.BookSection, SourceType.ConferenceProceedings, SourceType.Report),
        F("Ed_ition", s => s.Edition, (s, v) => s with { Edition = v }, SourceType.Book),
        F("_Volume", s => s.Volume, (s, v) => s with { Volume = v }, SourceType.JournalArticle),
        F("_Issue", s => s.Issue, (s, v) => s with { Issue = v }, SourceType.JournalArticle),
        F("Pa_ges", s => s.Pages, (s, v) => s with { Pages = v }, SourceType.BookSection, SourceType.JournalArticle, SourceType.ArticleInAPeriodical, SourceType.ConferenceProceedings),
        F("_URL", s => s.Url, (s, v) => s with { Url = v }, SourceType.InternetSite),
        F("Year accessed", s => s.YearAccessed, (s, v) => s with { YearAccessed = v }, SourceType.InternetSite),
        F("Month accessed", s => s.MonthAccessed, (s, v) => s with { MonthAccessed = v }, SourceType.InternetSite),
        F("Day accessed", s => s.DayAccessed, (s, v) => s with { DayAccessed = v }, SourceType.InternetSite),
    };

    /// <summary>A source's one line in the list: its author, title and year, as Word's Source Manager shows it.</summary>
    public static string Describe(Source s)
    {
        var who = s.Authors.Count > 0 ? Names(s.Authors) : s.Corporate;
        return string.Join("; ", new[] { who, s.Title }.Where(x => x.Length > 0)) + (s.Year.Length > 0 ? " (" + s.Year + ")" : "") + "  [" + s.Tag + "]";
    }

    /// <summary>
    /// A source as the dialog leaves it: blanks trimmed, the fields its kind
    /// lacks emptied, a tag made if it has none (unique among <paramref name="taken"/>).
    /// </summary>
    public static Source Finished(Source s, IEnumerable<string> taken)
    {
        foreach (var field in All)
            s = field.Set(s, field.For(s.Type) ? field.Get(s).Trim() : "");
        if (s.Tag.Trim().Length == 0) s = s with { Tag = Citations.NewTag(s, taken) };
        return s with { Tag = new string(s.Tag.Trim().Where(c => !char.IsWhiteSpace(c) && c != '"' && c != '\\').ToArray()) };
    }
}
