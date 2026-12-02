using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Mail merge's model (Phase 22): the CSV, the fields, one copy, and all of them.</summary>
public class MailMergeTests
{
    static readonly MailMergeSettings Settings = new() { DataSource = "people.csv", Fields = new[] { "FirstName", "Town", "Amount" } };

    static MergeData People() => MailMerge.ReadCsv("FirstName,Town,Amount\nAda,London,£40\nAlan,\"Milton Keynes, Bucks\",£25\n");

    [Fact]
    public void Csv_takes_quotes_doubled_quotes_line_breaks_and_the_separator_in_a_value()
    {
        var data = MailMerge.ReadCsv("﻿Name,Note,  \r\n\"O'Brien, Zoë\",\"Said \"\"hi\"\"\r\nthen left\",x\r\n\r\nBob,  plain  \n");
        Assert.Equal(new[] { "Name", "Note", "Column 3" }, data.Fields);
        Assert.Equal(2, data.Rows.Count);
        Assert.Equal(new[] { "O'Brien, Zoë", "Said \"hi\"\nthen left", "x" }, data.Rows[0]);
        Assert.Equal(new[] { "Bob", "plain" }, data.Rows[1]);
        Assert.Equal("", data.Record(1)["Column 3"]);   // a short row's missing value
    }

    [Fact]
    public void Csv_with_semicolons_as_Excel_saves_it_in_much_of_Europe()
    {
        var data = MailMerge.ReadCsv("Name;Amount\nAda;1,50\n");
        Assert.Equal(new[] { "Name", "Amount" }, data.Fields);
        Assert.Equal("1,50", data.Rows[0][1]);
    }

    [Fact]
    public void Only_the_lists_columns_are_fields()
    {
        var d = TextDocument.FromText("Dear «FirstName», «Bonjour» «town».");
        Assert.Equal(new[] { "FirstName", "town" }, MailMerge.FieldsIn(d, Settings));
        Assert.Empty(MailMerge.Missing(d, Settings, People()));
    }

    [Fact]
    public void A_copy_has_each_value_in_its_fields_formatting_and_the_rest_untouched()
    {
        var d = TextDocument.FromText("Dear «FirstName», from «Bonjour».");
        d.MapCharacterFormat(5, 11, f => f with { Bold = true });
        d.FinalSection = d.FinalSection with { Footer = new PageFurniture { Center = "For «FirstName» in «Town»" } };
        d.MailMerge = Settings;
        var ada = MailMerge.Fill(d, Settings, People().Record(0));
        Assert.Equal("Dear Ada, from «Bonjour».", ada.GetText());
        Assert.True(ada.CharacterFormatAt(6).Bold);
        Assert.Equal("For Ada in London", ada.FinalSection.Footer.Center);
        Assert.Null(ada.MailMerge);
    }

    [Fact]
    public void A_value_on_several_lines_stays_in_its_paragraph()
    {
        var data = MailMerge.ReadCsv("Address\n\"1 High St\nLondon\"\n");
        var copy = MailMerge.Fill(TextDocument.FromText("«Address»"), new MailMergeSettings { Fields = data.Fields }, data.Record(0));
        Assert.Single(copy.Paragraphs);
        Assert.Equal("1 High St" + TextDocument.LineBreak + "London", copy.GetText());
    }

    [Fact]
    public void Merging_makes_a_copy_each_on_a_page_of_its_own_tables_and_all()
    {
        var d = TextDocument.FromText("Dear «FirstName»,\nYou gave «Amount».");
        d.Insert(d.Length, TableOperations.BuildTable(TableOperations.NextTableId(d), 1, 2));
        d.Comments = new[] { new Comment { Id = 1, Author = "Rory", Text = "A note" } };
        var all = MailMerge.MergeAll(d, Settings, People());

        var text = all.GetText();
        Assert.Contains("Dear Ada,\nYou gave £40.", text);
        Assert.Contains("Dear Alan,\nYou gave £25.", text);
        var second = all.Paragraphs.ToList().FindIndex(p => p.Text == "Dear Alan,");
        Assert.Equal(BreakKind.Page, all.Paragraphs[second].Format.BreakBefore);
        Assert.Equal(BreakKind.None, all.Paragraphs[0].Format.BreakBefore);
        Assert.Equal(2, all.Tables().Count);
        Assert.Equal(2, all.Tables().Select(t => t.Format.Id).Distinct().Count());
        Assert.Empty(all.Comments);
    }

    [Fact]
    public void The_settings_are_kept_in_swdoc()
    {
        var d = TextDocument.FromText("«FirstName»");
        d.MailMerge = Settings;
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(d)).MailMerge;
        Assert.Equal(Settings.DataSource, back!.DataSource);
        Assert.Equal(Settings.Fields, back.Fields);
    }
}
