using System.Xml.Linq;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>
/// Citations and bibliographies (Phase 58), against Word: the fixtures are
/// sources Word was given and what Word showed for them in every style
/// (citations in the order cited, then the bibliography, italics between
/// asterisks).
/// </summary>
public class CitationsTests
{
    static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "bibliography", name);

    /// <summary>One probe: its sources, the order they were cited in (the one with "p. 23"), and Word's output style by style.</summary>
    public static IEnumerable<object[]> Probes()
    {
        foreach (var suffix in new[] { "", "-2", "-3" })
            foreach (var style in Enum.GetValues<CitationStyle>())
                yield return new object[] { suffix, style };
    }

    static (List<string> Cites, List<string> Bib) Word(string suffix, CitationStyle style)
    {
        var cites = new List<string>();
        var bib = new List<string>();
        var inStyle = false;
        foreach (var line in File.ReadAllLines(Fixture($"word{suffix}.txt")))
        {
            if (line.StartsWith("== ")) { inStyle = line.StartsWith("== " + Citations.WordName(style) + " ("); continue; }
            if (!inStyle) continue;
            var text = line.Trim();
            if (text.StartsWith("cite ")) cites.Add(text[(text.IndexOf(": ") + 2)..]);
            else if (text.StartsWith("bib: ")) bib.Add(text[5..].Trim());
        }
        // Word's IEEE puts each number in a cell of its own; here it starts the entry.
        if (style == CitationStyle.Ieee)
            bib = bib.Chunk(2).Select(pair => pair[0] + "\t" + pair[1]).ToList();
        return (cites, bib);
    }

    [Theory]
    [MemberData(nameof(Probes))]
    public void Matches_word(string suffix, CitationStyle style)
    {
        var (sources, _) = SourcesXml.Read(XElement.Load(Fixture($"sources{suffix}.xml")));
        var (wordCites, wordBib) = Word(suffix, style);
        var order = sources.Select(s => s.Tag).ToList();
        var numbers = Citations.Numbers(sources, order);
        var cites = sources.Select(s => Citations.Cite(s, style, s.Tag == "Smi19" ? "23" : "", numbers[s.Tag], sources)).ToList();
        Assert.Equal(wordCites, cites);
        var bib = Citations.Bibliography(sources, style, order).Select(Citations.Marked).ToList();
        Assert.Equal(wordBib, bib);
    }

    [Fact]
    public void Sources_round_trip_through_word_xml()
    {
        var (sources, style) = SourcesXml.Read(XElement.Load(Fixture("sources.xml")));
        Assert.Equal(9, sources.Count);
        Assert.Equal(CitationStyle.Apa, style);
        var again = SourcesXml.Read(XElement.Parse(SourcesXml.Write(sources, CitationStyle.Mla).ToString()));
        Assert.Equal(CitationStyle.Mla, again.Style);
        Assert.Equal(sources.Select(s => s with { Authors = s.Authors.ToList(), Editors = s.Editors.ToList() }).Select(Describe),
                     again.Sources.Select(Describe));
    }

    static string Describe(Source s) =>
        s.ToString() + "|" + s.Type + "|" + string.Join(";", s.Authors) + "|" + s.Corporate + "|" + string.Join(";", s.Editors) + "|" +
        string.Join(",", s.Year, s.Month, s.Day, s.City, s.Publisher, s.JournalName, s.PeriodicalTitle, s.Volume, s.Issue, s.Pages,
                    s.BookTitle, s.ConferenceName, s.InternetSiteTitle, s.Url, s.YearAccessed, s.MonthAccessed, s.DayAccessed, s.Edition);

    [Fact]
    public void Style_names_are_words()
    {
        foreach (var style in Enum.GetValues<CitationStyle>())
        {
            Assert.Equal(style, Citations.FromWord(Citations.WordName(style)));
            Assert.Equal(style, Citations.FromWord(Citations.WordFile(style)));
        }
        Assert.Null(Citations.FromWord("GOST - Name Sort"));
    }

    [Fact]
    public void New_tags_are_words_and_unique()
    {
        var smith = new Source { Authors = new[] { new Person("Smith", "John") }, Year = "2019" };
        Assert.Equal("Smi19", Citations.NewTag(smith, Array.Empty<string>()));
        Assert.Equal("Smi191", Citations.NewTag(smith, new[] { "Smi19" }));
        Assert.Equal("Roy", Citations.NewTag(new Source { Corporate = "Royal Society" }, Array.Empty<string>()));
    }

    [Fact]
    public void Numbers_follow_first_citation()
    {
        var sources = new[] { new Source { Tag = "A" }, new Source { Tag = "B" }, new Source { Tag = "C" } };
        var numbers = Citations.Numbers(sources, new[] { "C", "A", "C" });
        Assert.Equal(1, numbers["C"]);
        Assert.Equal(2, numbers["A"]);
        Assert.Equal(3, numbers["B"]);   // never cited: after the cited ones
    }
}

/// <summary>Citations through files (Phase 58): Word's own DOCX and RTF read, and .swdoc kept.</summary>
public class CitationFileTests
{
    static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "bibliography", name);

    /// <summary>The body as text, a citation as ⟨tag:pages⟩, the bibliography as ⟨bibliography⟩.</summary>
    static string Shown(TextDocument d) => string.Join(" ¶ ", d.Paragraphs.Select(p => string.Concat(p.Runs.Select(r =>
        r.Citation is { } c ? $"⟨{c.Tag}:{c.Pages}⟩" : r.IsBibliography ? "⟨bibliography⟩" : r.Text))).Where(t => t.Length > 0));

    [Theory]
    [InlineData("word-chicago.docx", CitationStyle.Chicago)]
    [InlineData("word-chicago.rtf", CitationStyle.Chicago)]
    [InlineData("word-ieee.docx", CitationStyle.Ieee)]
    public void Reads_words_files(string name, CitationStyle style)
    {
        var data = File.ReadAllBytes(Fixture(name));
        var d = name.EndsWith(".rtf") ? SharpWriter.Import.RtfImporter.Read(data) : SharpWriter.Import.DocxImporter.Read(data);
        Assert.Equal(6, d.Sources.Count);
        Assert.Equal(style, d.CitationStyle);
        Assert.Equal("See ⟨Smi19:23⟩ and ⟨Thr20:⟩ ¶ ⟨bibliography⟩", Shown(d));
        // What Word showed, worked out again.
        var cites = d.Paragraphs[0].Runs.Where(r => r.IsCitation).Select(r => Citations.Shown(d, r.Citation!)).ToList();
        Assert.Equal(style == CitationStyle.Ieee ? new[] { "[1, p. 23]", "[2]" } : new[] { "(Smith, The Art of Gardening 2019, 23)", "(Adams, Clark and Evans 2020)" }, cites);
        Assert.Equal(6, Citations.Entries(d).Count);
    }

    [Fact]
    public void Swdoc_keeps_sources_style_and_fields()
    {
        var (sources, _) = SourcesXml.Read(XElement.Load(Fixture("sources.xml")));
        var d = new TextDocument(new[]
        {
            new Paragraph(new[] { new Run("See "), Run.ForCitation(new CitationContent("Smi19", "23")) }),
            new Paragraph(new[] { Run.ForBibliography(new BibliographyContent()) }),
        }) { Sources = sources, CitationStyle = CitationStyle.Turabian };
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(d));
        Assert.Equal(CitationStyle.Turabian, back.CitationStyle);
        Assert.Equal(sources.Select(s => s.Tag), back.Sources.Select(s => s.Tag));
        Assert.Equal(sources[4].Editors.Single(), back.Sources[4].Editors.Single());
        Assert.Equal("See ⟨Smi19:23⟩ ¶ ⟨bibliography⟩", Shown(back));
        Assert.Equal(Citations.Entries(d).Select(Citations.Marked), Citations.Entries(back).Select(Citations.Marked));
    }

    [Fact]
    public void Field_instructions_read_back()
    {
        var c = new CitationContent("Smi19", "23-25");
        Assert.Equal(c, Citations.FromField(Citations.FieldInstruction(c)));
        Assert.Equal(new CitationContent("Smi19", "4 5"), Citations.FromField(@" CITATION Smi19 \l 1033 \p ""4 5"" "));
        Assert.Equal(new CitationContent("Bro15"), Citations.FromField(@"CITATION Bro15 \l 1033 \m Smi19"));
        Assert.Null(Citations.FromField("CITE Smi19"));
        Assert.True(Citations.IsBibliographyField(@" BIBLIOGRAPHY \l 1033 "));
        Assert.False(Citations.IsBibliographyField("INDEX"));
    }

    [Fact]
    public void Plain_text_shows_citations_and_entries()
    {
        var smith = new Source { Tag = "Smi19", Authors = new[] { new Person("Smith", "John") }, Title = "Gardens", Year = "2019", City = "London", Publisher = "Green" };
        var d = new TextDocument(new[]
        {
            new Paragraph(new[] { new Run("See "), Run.ForCitation(new CitationContent("Smi19")) }),
            new Paragraph(new[] { Run.ForBibliography(new BibliographyContent()) }),
        }) { Sources = new[] { smith } };
        Assert.Equal("See (Smith, 2019)\nSmith, J. (2019). Gardens. London: Green.", CrossReferences.PlainText(d, null));
    }
}

/// <summary>The compound file Word's RTF keeps its custom XML in (Phase 58): read as Word writes it, and written so it reads back.</summary>
public class CompoundFileTests
{
    static byte[] WordsDataStore()
    {
        var rtf = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "bibliography", "word-chicago.rtf"));
        var at = rtf.IndexOf(@"{\*\datastore", StringComparison.Ordinal) + 14;
        var hex = new string(rtf[at..rtf.IndexOf('}', at)].Where(Uri.IsHexDigit).ToArray());
        return Enumerable.Range(0, hex.Length / 2).Select(i => Convert.ToByte(hex.Substring(i * 2, 2), 16)).ToArray();
    }

    [Fact]
    public void Reads_words_data_store()
    {
        var store = WordsDataStore();
        var start = store.AsSpan().IndexOf(new byte[] { 0xD0, 0xCF, 0x11, 0xE0 });
        var streams = CompoundFile.Read(store[start..]);
        Assert.NotNull(streams);
        foreach (var (path, bytes) in streams!) Console.WriteLine($"{path.Replace("\u0003", "\u0003")}: {bytes.Length} {Convert.ToHexString(bytes.Take(48).ToArray())}");
        var item = streams.Single(s => s.Key.EndsWith("/Item")).Value;
        Assert.True(SourcesXml.IsSources(XElement.Parse(System.Text.Encoding.UTF8.GetString(item).TrimStart('﻿'))));
    }

    [Fact]
    public void Writes_what_it_reads()
    {
        var small = System.Text.Encoding.UTF8.GetBytes("<small/>");
        var large = Enumerable.Range(0, 9000).Select(i => (byte)(i % 251)).ToArray();
        var file = CompoundFile.Write(new[] { ("A/B/Item", small), ("A/B/\u0003Properties", new byte[] { 1, 2, 3 }), ("A/Big", large) });
        var back = CompoundFile.Read(file)!;
        Assert.Equal(small, back["A/B/Item"]);
        Assert.Equal(new byte[] { 1, 2, 3 }, back["A/B/\u0003Properties"]);
        Assert.Equal(large, back["A/Big"]);
    }
}

public class DataStoreTests
{
    [Fact]
    public void Our_data_store_reads_back()
    {
        var (sources, _) = SourcesXml.Read(XElement.Load(Path.Combine(AppContext.BaseDirectory, "Fixtures", "bibliography", "sources.xml")));
        var store = SourcesXml.DataStore(sources, CitationStyle.Mla, new[] { "Tay20" });
        Assert.Equal(new byte[] { 1, 5, 0, 0, 2, 0, 0, 0 }, store.Take(8).ToArray());   // an OLE object, as Word's
        var xml = SourcesXml.FromDataStore(Convert.ToHexString(store));
        Assert.NotNull(xml);
        var (back, style) = SourcesXml.Read(XElement.Parse(xml!));
        Assert.Equal(CitationStyle.Mla, style);
        Assert.Equal(sources.Select(s => s.Tag), back.Select(s => s.Tag));
    }

    [Fact]
    public void Source_fields_follow_the_kind()
    {
        var typed = SourceFields.Finished(new Source { Type = SourceType.Book, Authors = SourceFields.ParseNames("Smith, John A.; Ann Brown"), Title = " Gardens ", Year = "2019", JournalName = "dropped" }, Array.Empty<string>());
        Assert.Equal("Smith, John A.; Brown, Ann", SourceFields.Names(typed.Authors));
        Assert.Equal("Gardens", typed.Title);
        Assert.Equal("", typed.JournalName);   // a book has none
        Assert.Equal("Smi19", typed.Tag);
        Assert.Equal("Smith, John A.; Brown, Ann; Gardens (2019)  [Smi19]", SourceFields.Describe(typed));
    }
}
