using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>AutoCorrect's rules (Phase 19), by typing a paragraph a character at a time as the editor does.</summary>
public class AutoCorrectTests
{
    /// <summary>Types the text into an empty paragraph, correcting after each character; a final \n is Enter.</summary>
    static string Typed(string keys, AutoCorrectOptions? options = null)
    {
        options ??= AutoCorrectOptions.Default;
        var text = "";
        foreach (var c in keys)
        {
            if (c == '\n')
            {
                if (AutoCorrect.AfterTyping(text + "\n", options) is { } end) text = text.Remove(end.Start, end.Length).Insert(end.Start, end.Replacement);
                continue;
            }
            text += c;
            if (AutoCorrect.AfterTyping(text, options) is { } fix) text = text.Remove(fix.Start, fix.Length).Insert(fix.Start, fix.Replacement);
        }
        return text;
    }

    [Theory]
    [InlineData("\"Hello,\" she said. ", "“Hello,” she said. ")]
    [InlineData("It's 'quoted' here ", "It’s ‘quoted’ here ")]
    [InlineData("(\"in brackets\") ", "(“In brackets”) ")]   // and the paragraph's first word capitalised
    public void Quotes_curl_open_and_closed(string keys, string expected) => Assert.Equal(expected, Typed(keys));

    [Theory]
    [InlineData("This--that ", "This—that ")]
    [InlineData("Pages 10 - 12 ", "Pages 10 – 12 ")]
    [InlineData("A -- B ", "A – B ")]
    [InlineData("\"Yes\" - no ", "“Yes” – no ")]               // after a closing quote too
    [InlineData("A well-known one ", "A well-known one ")]   // a hyphen in a word stays
    public void Dashes(string keys, string expected) => Assert.Equal(expected, Typed(keys));

    [Theory]
    [InlineData("Copyright (c) 2026 ", "Copyright © 2026 ")]
    [InlineData("Go -> there ", "Go → there ")]
    [InlineData("Wait... ", "Wait… ")]
    [InlineData("Half 1/2 and 3/4 ", "Half ½ and ¾ ")]
    [InlineData("I saw teh cat ", "I saw the cat ")]
    [InlineData("Teh end ", "The end ")]                 // a capitalised slip keeps its capital
    [InlineData("so i went ", "So I went ")]
    [InlineData("We dont know ", "We don't know ")]
    public void The_list_and_fractions(string keys, string expected) => Assert.Equal(expected, Typed(keys));

    [Theory]
    [InlineData("the start. the next one ", "The start. The next one ")]
    [InlineData("Is it? yes. ", "Is it? Yes. ")]
    [InlineData("Some, e.g. apples ", "Some, e.g. apples ")]   // an abbreviation ends no sentence
    [InlineData("By J. smith ", "By J. smith ")]              // nor an initial
    [InlineData("the end\n", "The end")]                      // Enter ends a word too
    [InlineData("THis is it ", "This is it ")]
    [InlineData("CDs and DVDs ", "CDs and DVDs ")]
    public void Capitals(string keys, string expected) => Assert.Equal(expected, Typed(keys));

    [Fact]
    public void Each_kind_turns_off_by_itself_and_Enabled_turns_off_the_lot()
    {
        var all = AutoCorrectOptions.Default;
        Assert.Equal("\"teh\" -- ", Typed("\"teh\" -- ", all with { Enabled = false }));
        Assert.Equal("\"The\" ", Typed("\"teh\" ", all with { SmartQuotes = false }));
        Assert.Equal("This--that ", Typed("this--that ", all with { Dashes = false }));
        Assert.Equal("“The end” ", Typed("\"the end\" "));   // capitalised after its opening quote
        Assert.Equal("The teh ", Typed("the teh ", all with { ReplaceText = false }));
        Assert.Equal("the start ", Typed("the start ", all with { CapitalizeSentences = false }));
        Assert.Equal("1/2 ", Typed("1/2 ", all with { Fractions = false }));
        Assert.Equal("THis ", Typed("THis ", all with { TwoInitialCapitals = false }));
        Assert.Equal("Zoo ", Typed("zz ", all with { Entries = new[] { new AutoCorrectEntry("zz", "zoo") } }));
    }

    [Fact]
    public void Lists_begin_with_a_marker_at_a_paragraphs_start()
    {
        var on = AutoCorrectOptions.Default;
        Assert.Equal((3, ListKind.Number), AutoCorrect.ListStart("1. ", on));
        Assert.Equal((3, ListKind.Number), AutoCorrect.ListStart("1) ", on));
        Assert.Equal((2, ListKind.Bullet), AutoCorrect.ListStart("* ", on));
        Assert.Equal((2, ListKind.Bullet), AutoCorrect.ListStart("- ", on));
        Assert.Null(AutoCorrect.ListStart("2. ", on));
        Assert.Null(AutoCorrect.ListStart("a. ", on));
        Assert.Null(AutoCorrect.ListStart("x* ", on));
        Assert.Null(AutoCorrect.ListStart("1. ", on with { AutomaticLists = false }));
        Assert.Null(AutoCorrect.ListStart("1. ", on with { Enabled = false }));
    }
}
