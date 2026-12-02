using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Hyperlinks (Phase 26): the rules, AutoCorrect's, and links through .swdoc, RTF, Markdown and LaTeX.</summary>
public class HyperlinkTests
{
    static readonly CharacterFormat Plain = CharacterFormat.Default;
    static CharacterFormat To(string address) => Plain with { Link = address };

    /// <summary>"Read [the guide] now": the bracketed words a link.</summary>
    static TextDocument Sample(string address = "https://example.com/guide") => new(new[]
    {
        new Paragraph(new[] { new Run("Read ", Plain), new Run("the guide", To(address)), new Run(" now.", Plain) }, ParagraphFormat.Default),
    });

    /// <summary>Each run of a document's text with its link: "Read |the guide→https://…| now."</summary>
    static string Linked(TextDocument d) => string.Join(" ¶ ", d.Paragraphs.Select(p =>
        string.Join("|", Merge(p.Runs.Where(r => !r.IsObject)).Select(r => r.Link == null ? r.Text : $"{r.Text}→{r.Link}"))));

    /// <summary>Neighbouring runs with the same link as one, whatever else differs.</summary>
    static IEnumerable<(string Text, string? Link)> Merge(IEnumerable<Run> runs)
    {
        (string Text, string? Link)? current = null;
        foreach (var run in runs)
        {
            if (current is { } c && c.Link == run.Format.Link) current = (c.Text + run.Text, c.Link);
            else
            {
                if (current is { } done) yield return done;
                current = (run.Text, run.Format.Link);
            }
        }
        if (current is { } last) yield return last;
    }

    // ---- the rules ----------------------------------------------------------

    [Theory]
    [InlineData("www.example.com", "https://www.example.com")]
    [InlineData("example.com/page", "https://example.com/page")]
    [InlineData("http://example.com", "http://example.com")]
    [InlineData("  https://example.com/a?b=c  ", "https://example.com/a?b=c")]
    [InlineData("ada@example.org", "mailto:ada@example.org")]
    [InlineData("mailto:ada@example.org", "mailto:ada@example.org")]
    [InlineData("host.example.com:8080/x", "https://host.example.com:8080/x")]
    [InlineData("notes", "notes")]
    public void An_address_typed_bare_is_made_whole(string typed, string expected) => Assert.Equal(expected, Hyperlinks.Normalize(typed));

    [Theory]
    [InlineData("https://example.com", true)]
    [InlineData("http://example.com/x", true)]
    [InlineData("mailto:ada@example.org", true)]
    [InlineData("file:///C:/Windows/System32/calc.exe", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("ms-settings:", false)]
    [InlineData("example.com", false)]
    public void Only_web_and_mail_addresses_are_followed(string address, bool follows) => Assert.Equal(follows, Hyperlinks.CanFollow(address));

    [Theory]
    [InlineData("HYPERLINK \"https://example.com/a b\"", "https://example.com/a b")]
    [InlineData(" HYPERLINK \"mailto:ada@example.org\" \\o \"Write\"", "mailto:ada@example.org")]
    [InlineData("hyperlink https://example.com", "https://example.com")]
    [InlineData("HYPERLINK \\l \"_Toc123\"", "#bm:_Toc123")]
    [InlineData("MERGEFIELD Name", null)]
    [InlineData(null, null)]
    public void A_HYPERLINK_fields_address(string? instruction, string? expected) => Assert.Equal(expected, Hyperlinks.FieldTarget(instruction));

    [Fact]
    public void A_link_is_its_neighbouring_characters_with_the_same_address()
    {
        var d = Sample();
        Assert.Equal((5, 9, "https://example.com/guide"), Hyperlinks.At(d, 7));
        Assert.Equal((5, 9, "https://example.com/guide"), Hyperlinks.At(d, 5));    // at its start
        Assert.Equal((5, 9, "https://example.com/guide"), Hyperlinks.At(d, 14));   // just after its end
        Assert.Null(Hyperlinks.At(d, 2));
        Assert.Null(Hyperlinks.LinkOfCharacter(d, 14));
        Assert.Equal("https://example.com/guide", Hyperlinks.LinkOfCharacter(d, 13));
    }

    [Fact]
    public void Typing_inside_a_link_is_part_of_it_and_at_its_edges_is_not()
    {
        var d = Sample();
        var link = To("https://example.com/guide");
        Assert.Equal(link, Hyperlinks.ForTyping(d, 9, link));
        Assert.Null(Hyperlinks.ForTyping(d, 14, link).Link);   // after it
        Assert.Null(Hyperlinks.ForTyping(d, 5, link).Link);    // before it
        Assert.Same(Plain, Hyperlinks.ForTyping(d, 2, Plain));
    }

    [Theory]
    [InlineData("See www.example.com ", "www.example.com", "https://www.example.com")]
    [InlineData("Mail ada@example.org\n", "ada@example.org", "mailto:ada@example.org")]
    [InlineData("(https://example.com/a_(b)) ", "https://example.com/a_(b)", "https://example.com/a_(b)")]
    [InlineData("Go to https://example.com. ", "https://example.com", "https://example.com")]
    [InlineData("\"https://example.com/q?x=1\"\t", "https://example.com/q?x=1", "https://example.com/q?x=1")]
    public void AutoCorrect_links_an_address_a_space_or_Enter_finishes(string typed, string text, string address)
    {
        var found = AutoCorrect.LinkAfterTyping(typed, AutoCorrectOptions.Default);
        Assert.NotNull(found);
        Assert.Equal(text, typed.Substring(found.Value.Start, found.Value.Length));
        Assert.Equal(address, found.Value.Address);
    }

    [Theory]
    [InlineData("www.example.com")]       // not finished yet
    [InlineData("See www. ")]
    [InlineData("A sentence. Then ")]
    [InlineData("e.g. ")]
    [InlineData("version 1.2.3 ")]
    [InlineData("https:// ")]
    public void AutoCorrect_leaves_what_is_not_an_address(string typed) =>
        Assert.Null(AutoCorrect.LinkAfterTyping(typed, AutoCorrectOptions.Default));

    [Fact]
    public void AutoCorrect_linking_can_be_turned_off()
    {
        Assert.Null(AutoCorrect.LinkAfterTyping("www.example.com ", AutoCorrectOptions.Default with { LinkAddresses = false }));
        Assert.Null(AutoCorrect.LinkAfterTyping("www.example.com ", AutoCorrectOptions.Default with { Enabled = false }));
        // And a typed address is not corrected as a word (no capital at a sentence's start).
        Assert.Null(AutoCorrect.AfterTyping("www.example.com ", AutoCorrectOptions.Default));
    }

    [Fact]
    public void The_format_painter_neither_copies_nor_paints_over_a_link()
    {
        var d = Sample();
        var picked = FormatPainter.Copy(d, 6, 2);
        Assert.Null(picked.Character.Link);
        Assert.Equal("https://x.org", FormatPainter.Paint(To("https://x.org"), Plain with { Bold = true }).Link);
    }

    [Fact]
    public void An_RTF_link_reads_without_the_look_its_writer_gave_it()
    {
        var look = To("https://x.org") with { Foreground = Hyperlinks.LinkColour.ToLowerInvariant(), Underline = true };
        Assert.Equal(To("https://x.org"), Hyperlinks.WithoutLinkLook(look));
        var red = look with { Foreground = "#FF0000" };
        Assert.Equal(red, Hyperlinks.WithoutLinkLook(red));
        Assert.Equal(Plain with { Underline = true }, Hyperlinks.WithoutLinkLook(Plain with { Underline = true }));
    }

    // ---- places in the document (29) ----------------------------------------

    /// <summary>"See [the road]" linking to a heading "Part 1: The Road" further on, then that heading.</summary>
    static TextDocument WithPlace(string address = "#Part 1: The Road")
    {
        var styles = StyleSheet.CreateDefault();
        Paragraph Heading(string text) => new(new[] { new Run(text, styles.Get("Heading 1").Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get("Heading 1")));
        return new TextDocument(new[]
        {
            new Paragraph(new[] { new Run("See ", Plain), new Run("the road", To(address)), new Run(".", Plain) }, ParagraphFormat.Default),
            Heading("Introduction"),
            Heading("Part 1: The Road"),
            new Paragraph("Along it."),
        }) { Styles = styles };
    }

    [Theory]
    [InlineData("Part 1: The Road", "part-1-the-road")]
    [InlineData("  Rules & Tips  ", "rules--tips")]
    [InlineData("Über_Alles", "über_alles")]
    public void A_heading_slugs_as_GitHub_does(string heading, string slug) => Assert.Equal(slug, Hyperlinks.Slug(heading));

    [Fact]
    public void A_place_is_the_heading_its_name_matches_however_written()
    {
        var d = WithPlace();
        Assert.Equal(2, Hyperlinks.Target(d, "#Part 1: The Road"));
        Assert.Equal(2, Hyperlinks.Target(d, "#part 1 - the road"[..0] + "#PART 1: the road"));
        Assert.Equal(1, Hyperlinks.Target(d, "#introduction"));
        Assert.Null(Hyperlinks.Target(d, "#Nowhere"));
        Assert.Null(Hyperlinks.Target(d, "https://example.com"));
        Assert.Equal(new[] { "Introduction", "Part 1: The Road" }, Hyperlinks.Places(d));
        Assert.True(Hyperlinks.IsInternal("#x") && !Hyperlinks.CanFollow("#x"));
    }

    [Fact]
    public void Read_links_to_places_become_links_to_their_headings()
    {
        var d = WithPlace("#bm:_Ref7");
        d.MapCharacterFormat(0, 3, f => f with { Link = "#part-1-the-road" });   // "See" by an anchor's slug
        Hyperlinks.ResolvePlaces(d, new Dictionary<string, string> { ["_Ref7"] = "Part 1: The Road" });
        var links = d.Paragraphs[0].Runs.Where(r => r.Format.Link != null).ToList();
        Assert.Equal(new[] { "See", "the road" }, links.Select(r => r.Text.Trim()).Where(t => t.Length > 0));
        Assert.All(links, r => Assert.Equal("#Part 1: The Road", r.Format.Link));

        var nowhere = WithPlace("#bm:_Missing");
        Hyperlinks.ResolvePlaces(nowhere, new Dictionary<string, string>());
        Assert.Equal("See the road.", Linked(nowhere).Split(" ¶ ")[0]);   // the text kept, the link gone
    }

    [Fact]
    public void Markdown_writes_a_place_as_its_anchor_and_reads_it_back()
    {
        var markdown = MarkdownWriter.Write(WithPlace(), "doc-images").Text;
        Assert.Contains("See [the road](#part-1-the-road).", markdown);
        Assert.Equal("See |the road→#Part 1: The Road|.", Linked(MarkdownImporter.Read(markdown)).Split(" ¶ ")[0]);
    }

    [Fact]
    public void RTF_and_LaTeX_links_to_bookmarks_and_targets_are_read_as_places()
    {
        var rtf = RtfImporter.Read(
            @"{\rtf1\ansi{\stylesheet{\s1 heading 1;}}\pard See {\field{\*\fldinst {HYPERLINK \\l ""_Ref1""}}{\fldrslt {the road}}}.\par" +
            @"\pard\s1\outlinelevel0{\*\bkmkstart _Ref1}Part 1: The Road{\*\bkmkend _Ref1}\par\pard Along it.\par}");
        Assert.Equal("See |the road→#Part 1: The Road|.", Linked(rtf).Split(" ¶ ")[0]);

        var tex = LatexImporter.Read(@"\documentclass{article}\begin{document}See \hyperlink{part-1-the-road}{the road}." +
                                     @"\hypertarget{part-1-the-road}{}\section*{Part 1: The Road}Along it.\end{document}");
        Assert.Equal("See |the road→#Part 1: The Road|.", Linked(tex).Split(" ¶ ")[0]);
    }

    // ---- through the formats -----------------------------------------------

    [Fact]
    public void Swdoc_keeps_links()
    {
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(Sample()));
        Assert.Equal("Read |the guide→https://example.com/guide| now.", Linked(back));
        Assert.DoesNotContain("Link", DocumentFile.Serialize(TextDocument.FromText("plain")));
    }

    [Fact]
    public void RTF_HYPERLINK_fields_are_read_as_links()
    {
        var d = RtfImporter.Read(
            @"{\rtf1\ansi{\colortbl;\red5\green99\blue193;}\pard Read {\field{\*\fldinst {HYPERLINK ""https://example.com/guide""}}{\fldrslt {\plain\cf1\ul the guide}}} now.\par" +
            @"\pard {\field{\*\fldinst HYPERLINK \\l ""_Toc1""}{\fldrslt In here}} and {\field{\*\fldinst {HYPERLINK ""mailto:ada@example.org""}}{\fldrslt {\b Ada}}}\par}");
        Assert.Equal("Read |the guide→https://example.com/guide| now. ¶ In here and |Ada→mailto:ada@example.org", Linked(d));

        // The link's own blue and underline were its look: gone. Ada's bold is her own: kept.
        var guide = d.Paragraphs[0].Runs.First(r => r.Format.Link != null).Format;
        Assert.Equal("", guide.Foreground);
        Assert.False(guide.Underline);
        Assert.True(d.Paragraphs[1].Runs.Last().Format.Bold);
    }

    [Theory]
    [InlineData("Read [the guide](https://example.com/guide) now.", "Read |the guide→https://example.com/guide| now.")]
    [InlineData("Mail <ada@example.org> or <https://example.com>.", "Mail |ada@example.org→mailto:ada@example.org| or |https://example.com→https://example.com|.")]
    [InlineData("See https://example.com/a_(b), or www.example.com.", "See |https://example.com/a_(b)→https://example.com/a_(b)|, or |www.example.com→https://www.example.com|.")]
    [InlineData("A [**bold** link](https://x.org/a(b)c) here", "A |bold link→https://x.org/a(b)c| here")]
    [InlineData("An [anchor](#top) only", "An anchor only")]
    [InlineData("`https://example.com` in code", "https://example.com in code")]
    public void Markdown_links_are_read(string markdown, string expected) => Assert.Equal(expected, Linked(MarkdownImporter.Read(markdown)));

    [Fact]
    public void Markdown_writes_links_and_reads_them_back()
    {
        var d = new TextDocument(new[]
        {
            new Paragraph(new[]
            {
                new Run("Read ", Plain), new Run("the ", To("https://example.com/a b")), new Run("guide", To("https://example.com/a b") with { Bold = true }),
                new Run(", mail ", Plain), new Run("ada@example.org", To("mailto:ada@example.org")),
                new Run(" or see ", Plain), new Run("https://example.com/x_y", To("https://example.com/x_y")), new Run(".", Plain),
            }, ParagraphFormat.Default),
        });
        var markdown = MarkdownWriter.Write(d, "doc-images").Text;
        Assert.Equal("Read [the **guide**](https://example.com/a%20b), mail <ada@example.org> or see <https://example.com/x_y>.\n", markdown);
        Assert.Equal("Read |the guide→https://example.com/a%20b|, mail |ada@example.org→mailto:ada@example.org| or see |https://example.com/x_y→https://example.com/x_y|.",
                     Linked(MarkdownImporter.Read(markdown)));
    }

    [Fact]
    public void LaTeX_href_and_url_are_read_as_links()
    {
        var d = LatexImporter.Read(@"\documentclass{article}\begin{document}Read \href{https://example.com/a\_b\#c}{\textbf{the} guide} or \url{https://example.com/x} now.\end{document}");
        Assert.Equal("Read |the guide→https://example.com/a_b#c| or |https://example.com/x→https://example.com/x| now.", Linked(d));
    }
}
