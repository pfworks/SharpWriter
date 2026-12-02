using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Phase 49: sorting as Word sorts: every expected order here is the one Word gave for the same items (FEATURES.md, Phase 49).</summary>
public class SortingTests
{
    private static string Sorted(string[] items, SortType type = SortType.Text, bool descending = false, bool header = false) =>
        string.Join(" | ", Sorting.SortParagraphs(items.Select(i => new Paragraph(i)).ToList(),
            new SortOptions { Keys = new[] { new SortKey(0, type, descending) }, HeaderRow = header }).Select(p => p.Text));

    [Fact]
    public void Text_ignores_capitals_and_keeps_ties_in_order_as_Word_s()
    {
        var words = new[] { "banana", "Apple", "cherry", "apple", "Banana", "apricot" };
        Assert.Equal("Apple | apple | apricot | banana | Banana | cherry", Sorted(words));
        Assert.Equal("cherry | banana | Banana | apricot | Apple | apple", Sorted(words, descending: true));
    }

    [Fact]
    public void Text_sorts_digits_by_character_before_letters_as_Word_s()
    {
        Assert.Equal("10 | 9 | a10 | a9 | B1 | b2", Sorted(new[] { "b2", "a10", "a9", "10", "9", "B1" }));
    }

    [Fact]
    public void Numbers_by_the_first_number_those_without_one_first_as_Word_s()
    {
        var numbers = new[] { "10 pears", "9 plums", "no number", "2.5 figs", "-3 debts", "1,200 seeds", "also none" };
        Assert.Equal("no number | also none | -3 debts | 2.5 figs | 9 plums | 10 pears | 1,200 seeds", Sorted(numbers, SortType.Number));
        Assert.Equal("1,200 seeds | 10 pears | 9 plums | 2.5 figs | -3 debts | no number | also none", Sorted(numbers, SortType.Number, descending: true));
    }

    [Fact]
    public void Dates_those_that_are_none_first()
    {
        Assert.Equal("not a date | 25 December 2022 | 2024-01-15 | 3 March 2024", Sorted(new[] { "3 March 2024", "not a date", "2024-01-15", "25 December 2022" }, SortType.Date));
    }

    [Fact]
    public void A_header_paragraph_stays_first_and_fields_sort_by_their_separator()
    {
        Assert.Equal("Fruit | apple | pear", Sorted(new[] { "Fruit", "pear", "apple" }, header: true));
        var rows = new[] { "Smith,John,3", "Brown,Ann,10", "Smith,Adam,1" }.Select(t => new Paragraph(t)).ToList();
        var byName = Sorting.SortParagraphs(rows, new SortOptions { Separator = ',', Keys = new[] { new SortKey(1), new SortKey(2) } });
        Assert.Equal(new[] { "Brown,Ann,10", "Smith,Adam,1", "Smith,John,3" }, byName.Select(p => p.Text));
        var byNumber = Sorting.SortParagraphs(rows, new SortOptions { Separator = ',', Keys = new[] { new SortKey(3, SortType.Number, Descending: true) } });
        Assert.Equal(new[] { "Brown,Ann,10", "Smith,John,3", "Smith,Adam,1" }, byNumber.Select(p => p.Text));
    }

    [Fact]
    public void Case_sensitive_tells_capitals_apart()
    {
        var sorted = Sorting.SortParagraphs(new[] { "apple", "Apple" }.Select(t => new Paragraph(t)).ToList(), new SortOptions { CaseSensitive = true });
        Assert.Equal(new[] { "apple", "Apple" }, sorted.Select(p => p.Text));   // lower before upper, the culture's order
    }

    [Fact]
    public void Table_rows_sort_below_the_header()
    {
        var table = TableOperations.BuildTable(1, 3, 2);
        var cells = new[] { "Name", "Age", "Zoe", "30", "Adam", "9" };
        var at = 0;
        var paragraphs = table.Paragraphs.Select(p => p.Format.InTable ? new Paragraph(new[] { new Run(cells[at++]) }, p.Format) : p).ToList();
        var document = new TextDocument(paragraphs.Concat(new[] { new Paragraph("") }).ToList());
        var region = document.Tables()[0];
        var sorted = TableOperations.SortRows(region, document.Paragraphs, new SortOptions(), headerRows: 1)!;
        Assert.Equal(new[] { "Name", "Age", "Adam", "9", "Zoe", "30" }, sorted.Paragraphs.Where(p => p.Format.InTable).Select(p => p.Text));
        var byAge = TableOperations.SortRows(region, document.Paragraphs, new SortOptions { Keys = new[] { new SortKey(1, SortType.Number) } }, 1)!;
        Assert.Equal(new[] { "Name", "Age", "Adam", "9", "Zoe", "30" }, byAge.Paragraphs.Where(p => p.Format.InTable).Select(p => p.Text));
        var byAgeDown = TableOperations.SortRows(region, document.Paragraphs, new SortOptions { Keys = new[] { new SortKey(1, SortType.Number, true) } }, 1)!;
        Assert.Equal(new[] { "Name", "Age", "Zoe", "30", "Adam", "9" }, byAgeDown.Paragraphs.Where(p => p.Format.InTable).Select(p => p.Text));
    }
}
