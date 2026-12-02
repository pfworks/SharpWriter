using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    /// <summary>
    /// Three sections, each long enough for two pages, all with a footer of
    /// "{page} of {pages}"; the second and third link to the first's. The
    /// second starts its numbering at <paramref name="secondStart"/>, the
    /// third at <paramref name="thirdStart"/>, and <paramref name="thirdBreak"/>
    /// says how the third begins.
    /// </summary>
    static TextDocument Numbered(int? secondStart, int? thirdStart = null, SectionStart thirdBreak = SectionStart.NextPage,
                                 int? firstStart = null)
    {
        var paragraphs = new List<Paragraph>();
        for (var section = 0; section < 3; section++)
            for (var i = 0; i < 12; i++)
                paragraphs.Add(new Paragraph($"Section {section + 1}, paragraph {i + 1}. {Long}"));

        var footer = new PageFurniture { Center = "{page} of {pages}" };
        SectionFormat Ending(int? start, SectionStart next, bool linked) =>
            new() { Footer = footer, FooterLinked = linked, PageNumberStart = start, Break = next };

        paragraphs[11] = paragraphs[11].WithFormat(paragraphs[11].Format with { SectionEnd = Ending(firstStart, SectionStart.NextPage, false) });
        paragraphs[23] = paragraphs[23].WithFormat(paragraphs[23].Format with { SectionEnd = Ending(secondStart, thirdBreak, true) });

        return new TextDocument(paragraphs) { FinalSection = Ending(thirdStart, SectionStart.NextPage, true) };
    }

    static void PageNumbers()
    {
        Console.WriteLine("Page numbers restarting per section");

        string Numbers(Probe probe) =>
            string.Join(" ", probe.FurnitureTexts(footer: true).Select(t => t.Split('|')[1].Split(' ')[0]));

        string Sections(Probe probe) => string.Join(" ", probe.Pages().Select(p => p.Section));

        // Carrying on: one count through the document, as before.
        var (_, plain) = Laid(Numbered(null), EditorViewMode.Page);
        var plainPages = plain.Pages().Count;
        Check("without a restart the pages count on through every section",
              Numbers(plain) == string.Join(" ", Enumerable.Range(1, plainPages)) && plainPages >= 6,
              $"{Numbers(plain)}  (sections {Sections(plain)})");
        Check("and {pages} is the whole document's page count",
              plain.FurnitureTexts(footer: true).All(t => t.EndsWith($" of {plainPages}|")));

        // The second section restarts at 1.
        var (_, restarted) = Laid(Numbered(1), EditorViewMode.Page);
        var pages = restarted.Pages();
        var expected = new List<int>();
        for (var i = 0; i < pages.Count; i++)
            expected.Add(i > 0 && pages[i].Section == 1 && pages[i - 1].Section == 0 ? 1 : i == 0 ? 1 : expected[^1] + 1);
        Check("a section that restarts at 1 numbers its first page 1, and the next section carries on from it",
              Numbers(restarted) == string.Join(" ", expected) && expected.Count(n => n == 1) == 2,
              $"{Numbers(restarted)}  (sections {Sections(restarted)})");
        Check("{pages} still counts every page",
              restarted.FurnitureTexts(footer: true).All(t => t.EndsWith($" of {pages.Count}|")));

        // The first section can start anywhere; a later one at 0.
        var (_, odd) = Laid(Numbered(null, thirdStart: 0, firstStart: 10), EditorViewMode.Page);
        var oddNumbers = Numbers(odd).Split(' ').Select(int.Parse).ToList();
        var oddPages = odd.Pages();
        var thirdFirst = oddPages.FindIndex(p => p.Section == 2);
        Check("the first section can start at 10, and a later one at 0",
              oddNumbers[0] == 10 && oddNumbers[thirdFirst] == 0 && oddNumbers[thirdFirst - 1] == 10 + thirdFirst - 1,
              $"{Numbers(odd)}  (sections {Sections(odd)})");

        // A continuous section restarts on the first page it has of its own.
        var (_, continuous) = Laid(Numbered(null, thirdStart: 50, thirdBreak: SectionStart.Continuous), EditorViewMode.Page);
        var cPages = continuous.Pages();
        var cNumbers = Numbers(continuous).Split(' ').Select(int.Parse).ToList();
        var ownFirst = cPages.FindIndex(p => p.Section == 2);
        Check("a continuous section restarts on its first page of its own, not on the page it shares",
              ownFirst > 0 && cNumbers[ownFirst] == 50 && cNumbers[ownFirst - 1] == ownFirst,
              $"{Numbers(continuous)}  (sections {Sections(continuous)})");

        // Set through the editor, as the Header and Footer dialog does, and set back.
        // (Section properties are outside undo, like page setup.)
        var (editor, probe) = Laid(Numbered(null), EditorViewMode.Page);
        var before = Numbers(probe);
        var second = editor.Sections[1];
        editor.SetSectionFormat(1, second.Format with { PageNumberStart = 100 });
        Laid(editor);
        var after = Numbers(probe).Split(' ').Select(int.Parse).ToList();
        var secondFirst = probe.Pages().FindIndex(p => p.Section == 1);
        Check("a restart set through the editor renumbers the pages", after[secondFirst] == 100, Numbers(probe));
        editor.SetSectionFormat(1, editor.Sections[1].Format with { PageNumberStart = null });
        Laid(editor);
        Check("and continuing again puts the old numbers back", Numbers(probe) == before, Numbers(probe));

        // A preface numbered i, ii, then the body from 1, and an appendix lettered.
        var (lettered, letteredProbe) = Laid(Numbered(1), EditorViewMode.Page);
        lettered.SetSectionFormat(0, lettered.Sections[0].Format with { PageNumberFormat = PageNumberFormat.LowerRoman });
        lettered.SetSectionFormat(2, lettered.Sections[2].Format with { PageNumberFormat = PageNumberFormat.UpperLetter, PageNumberStart = 1 });
        Laid(lettered);
        Check("a roman preface, a body from 1 and a lettered appendix: i ii 1 2 A B",
              Numbers(letteredProbe) == "i ii 1 2 A B", $"{Numbers(letteredProbe)}  (sections {Sections(letteredProbe)})");
        Check("and {pages} stays in figures",
              letteredProbe.FurnitureTexts(footer: true).All(t => t.EndsWith(" of 6|")));

        // The text screen has no headers or footers, so nothing to number; print preview
        // draws the same pages, and so the same numbers.
    }

    static void Laid(DocumentEditor editor)
    {
        editor.InvalidateMeasure();
        editor.Measure(new Avalonia.Size(1300, 900));
        editor.Arrange(new Avalonia.Rect(0, 0, 1300, 900));
    }
}
