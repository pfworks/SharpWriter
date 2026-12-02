using Avalonia;
using Avalonia.Media.Imaging;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    /// <summary>Phase 55: automatic hyphenation, as Word's, by TeX's patterns; the zone, capitals, "Don't hyphenate", optional hyphens.</summary>
    static void HyphenationChecks()
    {
        Console.WriteLine("Hyphenation (55)");
        var sheet = StyleSheet.CreateDefault(CharacterFormat.Default with { FontFamily = "Georgia", FontSize = 12 });
        var body = sheet.Get(StyleSheet.NormalStyle).Character;
        const string text = "Extraordinary circumstances notwithstanding, the administration's comprehensive reorganization " +
                            "necessitated considerable experimentation, unquestionably complicating international communications " +
                            "and characteristically overwhelming departmental representatives.";
        TextDocument Doc(HyphenationSettings settings, ParagraphFormat? format = null, string words = text) =>
            new(new[] { new Paragraph(new[] { new Run(words, body) }, format ?? ParagraphFormat.Default with { Alignment = ParagraphAlignment.Justify }) })
            { Styles = sheet, Hyphenation = settings };
        var on = HyphenationSettings.Default with { Automatic = true };

        var (off, _) = Laid(Doc(HyphenationSettings.Default), EditorViewMode.Draft, 420, 700);
        Check("off (Word's default): no word broken", off.HyphenatedForTesting().Count == 0);

        var (hyphenated, _) = Laid(Doc(on), EditorViewMode.Draft, 420, 700);
        var ends = hyphenated.HyphenatedForTesting();
        Check("on: lines end in part of a word and a hyphen", ends.Count > 0, string.Join(" | ", ends.Select(e => e.Split(' ').Last())));

        // Each break is one TeX's patterns allow, two letters at least before it and three after.
        var words = text.Split(' ', ',', '.').Where(w => w.Length > 0).ToList();
        bool Allowed(string end)
        {
            var part = end.TrimEnd('-').Split(' ').Last();
            var word = words.FirstOrDefault(w => w.StartsWith(part, StringComparison.Ordinal) && w.Length > part.Length);
            return word != null && Hyphenator.English.Points(word).Contains(part.Length);
        }
        Check("each break is where the patterns allow", ends.All(Allowed), string.Join(" | ", ends.Where(e => !Allowed(e))));
        Check("the text is unchanged, and fewer or as many lines", hyphenated.Document.GetText() == text &&
              hyphenated.LinesLaid().Count <= off.LinesLaid().Count, $"{off.LinesLaid().Count} -> {hyphenated.LinesLaid().Count}");
        var lines = hyphenated.LinesLaid();
        var firstBroken = lines.Zip(lines.Skip(1)).FirstOrDefault(p => p.Second.InnerStart > 0 && char.IsLetter(text[p.Second.InnerStart - 1]));
        Check("the next line starts inside the word, where the first part ended", firstBroken != default);

        using (var bmp = new RenderTargetBitmap(new PixelSize(420, 300), new Vector(96, 96)))
        {
            bmp.Render(hyphenated);
            bmp.Save(Path.Combine(AppContext.BaseDirectory, "shots", "hyphenation.png"));
        }

        // A zone wider than any gap: nothing broken. Capitals left whole when Word's box is unticked.
        var (zoned, _) = Laid(Doc(on with { Zone = 400 }), EditorViewMode.Draft, 420, 700);
        Check("a zone wider than any line's room: no word broken", zoned.HyphenatedForTesting().Count == 0);
        var capitals = text.ToUpperInvariant();
        var (caps, _) = Laid(Doc(on, words: capitals), EditorViewMode.Draft, 420, 700);
        var (noCaps, _) = Laid(Doc(on with { Caps = false }, words: capitals), EditorViewMode.Draft, 420, 700);
        Check("words in capitals broken by default, as Word's; not with Hyphenate words in CAPS off",
              caps.HyphenatedForTesting().Count > 0 && noCaps.HyphenatedForTesting().Count == 0);

        // Don't hyphenate, on the paragraph.
        var (dont, _) = Laid(Doc(on, ParagraphFormat.Default with { Alignment = ParagraphAlignment.Justify, NoHyphenation = true }), EditorViewMode.Draft, 420, 700);
        Check("Don't hyphenate: none in that paragraph", dont.HyphenatedForTesting().Count == 0);

        // Consecutive hyphens limited to one: never two lines in a row.
        var (limited, _) = Laid(Doc(on with { ConsecutiveLimit = 1, Zone = 0 }), EditorViewMode.Draft, 300, 900);
        var laid = limited.LinesLaid();
        var marks = limited.HyphenatedForTesting();
        Check("a limit of one hyphen in a row: no two hyphenated lines together", marks.Count > 0 && !HasTwoInARow(limited), $"{marks.Count} hyphens");

        // An optional hyphen (Ctrl+-): with hyphenation off, a line ending at it shows it.
        var optional = "Some extra­ordinarily long words: extra­ordinarily, extra­ordinarily, extra­ordinarily, extra­ordinarily.";
        var (manual, _) = Laid(Doc(HyphenationSettings.Default, ParagraphFormat.Default, optional), EditorViewMode.Draft, 260, 700);
        using (var optionalShot = new RenderTargetBitmap(new PixelSize(260, 160), new Vector(96, 96)))
        {
            optionalShot.Render(manual);
            optionalShot.Save(Path.Combine(AppContext.BaseDirectory, "shots", "optional-hyphens.png"));
        }
        var shown = manual.HyphenatedForTesting();
        Check("a line ending at an optional hyphen shows a hyphen; the others stay hidden", shown.Count > 0 && shown.All(s => s.EndsWith("extra-")), string.Join(" | ", shown));
    }

    /// <summary>Whether two lines one after another both end in a hyphen.</summary>
    static bool HasTwoInARow(DocumentEditor editor)
    {
        var marked = editor.HyphenatedForTesting();
        var lines = editor.LinesLaid();
        var text = editor.Document.Paragraphs[0].Text;
        var flags = lines.Select((l, i) => i + 1 < lines.Count && lines[i + 1].InnerStart > 0 && char.IsLetter(text[lines[i + 1].InnerStart - 1])).ToList();
        return flags.Zip(flags.Skip(1)).Any(p => p.First && p.Second);
    }
}
