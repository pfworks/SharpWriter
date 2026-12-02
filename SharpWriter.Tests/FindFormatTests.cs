using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>
/// Find and Replace with formatting (Phase 62.2), as Word's Format button:
/// formatting alone finds each stretch with it; words with formatting only
/// where they have it; Replace gives formatting, with new words or, nothing
/// typed, to the words found; "not" and "any" as Word's.
/// </summary>
public class FindFormatTests
{
    static readonly CharacterFormat Plain = CharacterFormat.Default;
    static readonly CharacterFormat Bold = Plain with { Bold = true };

    /// <summary>"The cat sat. A bold cat here." with "bold cat" in bold, and a heading.</summary>
    static TextDocument Sample() => new(new[]
    {
        new Paragraph(new[] { new Run("The cat sat. A ", Plain), new Run("bold cat", Bold), new Run(" here.", Plain) }),
        new Paragraph(new[] { new Run("Heading cat", Plain) }, ParagraphFormat.Default with { StyleName = "Heading 1" }),
    });

    sealed class Target : IFindTarget
    {
        public readonly TextDocument Document = Sample();
        public readonly List<TextReplacement> Replaced = new();
        public string DocumentText => Document.GetText();
        public (int Start, int Length) Selection { get; set; }
        public int CaretIndex => Selection.Start;
        public void SelectRange(int start, int length) => Selection = (start, length);
        public void ReplaceRange(int start, int length, string replacement) => Replaced.Add(new TextReplacement(start, length, replacement));
        public void ReplaceSpans(IReadOnlyList<TextReplacement> replacements) => Replaced.AddRange(replacements);
        public IReadOnlyList<(int Start, int Length)> FormatSpans(FindFormat format) => FormatSearch.Spans(Document, format);
    }

    [Fact]
    public void Formatting_alone_finds_each_stretch_with_it()
    {
        var target = new Target();
        var session = new FindSession(target) { FindFormat = new FindFormat { Bold = true } };
        Assert.Equal("1 match.", session.Count());
        session.FindNext();
        Assert.Equal((15, 8), target.Selection);   // "bold cat"
        Assert.Equal("bold cat", target.DocumentText.Substring(15, 8));
    }

    [Fact]
    public void Words_with_formatting_only_where_they_have_it()
    {
        var target = new Target();
        var session = new FindSession(target) { Term = "cat" };
        Assert.Equal("3 matches.", session.Count());
        session.FindFormat = new FindFormat { Bold = true };
        Assert.Equal("1 match.", session.Count());
        session.FindFormat = new FindFormat { Bold = false };       // not bold
        Assert.Equal("2 matches.", session.Count());
        session.FindFormat = new FindFormat { StyleName = "Heading 1" };
        Assert.Equal("1 match.", session.Count());
        session.FindFormat = new FindFormat { Italic = true };
        Assert.Equal("Cannot find “cat”.", session.FindNext());
    }

    [Fact]
    public void Replace_gives_formatting()
    {
        // Words and formatting: each cat becomes dog, in italic.
        var target = new Target();
        var session = new FindSession(target) { Term = "cat", Replacement = "dog", ReplaceFormat = new FindFormat { Italic = true } };
        Assert.Equal("Replaced 3 occurrences.", session.ReplaceAll());
        Assert.All(target.Replaced, r => Assert.Equal(("dog", true, false), (r.Text, r.Format!.Italic, r.KeepText)));

        // Formatting and nothing typed: the words stay, given the formatting.
        target = new Target();
        session = new FindSession(target) { FindFormat = new FindFormat { Bold = true }, ReplaceFormat = new FindFormat { Bold = false, Foreground = "#FF0000" } };
        Assert.Equal("Replaced 1 occurrence.", session.ReplaceAll());
        var kept = Assert.Single(target.Replaced);
        Assert.True(kept.KeepText);
        Assert.Equal(("bold cat", false, "#FF0000"), (kept.Text, kept.Format!.Bold, kept.Format.Foreground));
    }

    [Fact]
    public void The_format_applied_and_described()
    {
        var given = new FindFormat { Bold = true, Italic = false, FontSize = 14, Highlighted = true }.Apply(Plain with { Italic = true });
        Assert.Equal((true, false, 14.0, "#FFFF00"), (given.Bold, given.Italic, given.FontSize, given.Highlight));
        Assert.Equal("Format: Font: 14 pt, Bold, Not Italic, Highlight, Style: Quote",
                     new FindFormat { Bold = true, Italic = false, FontSize = 14, Highlighted = true, StyleName = "Quote" }.Describe());
        Assert.True(new FindFormat().IsEmpty);
        Assert.Equal("", new FindFormat().Describe());
    }
}
