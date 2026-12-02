using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SharpWriter.Model;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace srd;

/// <summary>
/// Reads the SRD 5.2.1 PDF into #Writer's library: monsters as stat blocks,
/// spells, magic items and conditions as paragraphs. The PDF's fonts say what
/// each line is — a 15-point GillSans name begins a monster, Optima Bold labels
/// its properties, a 12-point GillSans heading begins a spell, item or glossary
/// entry, a first-line indent begins a paragraph — so the reading goes by them.
/// </summary>
static class Extract
{
    // The printed page numbers, which are the PDF's: where each part is.
    const int SpellsFrom = 104, SpellsTo = 175, GlossaryFrom = 176, GlossaryTo = 191,
              ItemsFrom = 204, ItemsTo = 253, MonstersFrom = 258, MonstersTo = 364;

    public static int Run(string pdf)
    {
        using var document = PdfDocument.Open(pdf);
        var monsters = Monsters(Stream(document, MonstersFrom, MonstersTo)).ToList();
        var spells = Entries(Stream(document, SpellsFrom, SpellsTo))
            .Where(e => SpellLine.IsMatch(e.Summary)).Select(e => e with { Kind = SrdKind.Spell }).ToList();
        var items = Entries(Stream(document, ItemsFrom, ItemsTo))
            .Where(e => ItemLine.IsMatch(e.Summary)).Select(e => e with { Kind = SrdKind.MagicItem }).ToList();
        var conditions = Entries(Stream(document, GlossaryFrom, GlossaryTo), summaryLine: false)
            .Where(e => e.Name.EndsWith("[Condition]", StringComparison.Ordinal))
            .Select(e => e with { Kind = SrdKind.Condition, Name = e.Name.Replace("[Condition]", "").Trim(), Summary = "Condition" }).ToList();

        var library = new SrdLibrary
        {
            System = AdventureSystem.Dnd5e.Id,
            Source = "SRD 5.2.1",
            Credit = AdventureSystem.Dnd5e.Credit,
            Entries = monsters.Concat(spells).Concat(items).Concat(conditions).ToList(),
        };

        var output = Path.Combine(RepoRoot(), "SharpWriter", "Assets", "srd-5.2.1.json");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllText(output, library.ToJson(), new UTF8Encoding(false));
        Console.WriteLine($"{monsters.Count} monsters, {spells.Count} spells, {items.Count} magic items, {conditions.Count} conditions");
        Console.WriteLine($"wrote {output} ({new FileInfo(output).Length / 1024} KB)");
        foreach (var problem in Problems.Take(40)) Console.WriteLine("  PROBLEM  " + problem);
        if (Problems.Count > 40) Console.WriteLine($"  ... and {Problems.Count - 40} more");
        return 0;
    }

    static readonly List<string> Problems = new();

    static readonly Regex SpellLine = new(@"^(Level \d+ [A-Z][a-z]+|[A-Z][a-z]+ Cantrip) \(", RegexOptions.Compiled);
    static readonly Regex ItemLine = new(@"\b(Common|Uncommon|Rare|Very Rare|Legendary|Artifact|Rarity Varies|Varies)\b", RegexOptions.Compiled);

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "SharpWriter", "SharpWriter.csproj"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Not inside the repository.");
    }

    // ========================================
    // LINES
    // ========================================

    /// <summary>A word with what its font says: bold, italic, the face, the size.</summary>
    sealed record W(string Text, bool Bold, bool Italic, string Face, double Size)
    {
        public bool Gill => Face.StartsWith("GillSans", StringComparison.Ordinal);
        public bool GillHeavy => Face.StartsWith("GillSans-SemiBold", StringComparison.Ordinal);
    }

    /// <summary>A line: where it starts, how far that is past its column's left edge, and its words.</summary>
    sealed record L(double X, double Indent, List<W> Words, int Page)
    {
        public string Text => string.Join(" ", Words.Select(w => w.Text));
        public W First => Words[0];
    }

    /// <summary>The lines of a range of pages in reading order: each page's left column, then its right. Page footers left out.</summary>
    static IEnumerable<L> Stream(PdfDocument document, int from, int to)
    {
        for (var n = from; n <= to; n++)
        {
            var page = document.GetPage(n);
            var lines = Dump.Lines(page).Where(l => l.Y > 45).ToList();
            var middle = page.Width / 2;
            foreach (var column in lines.GroupBy(l => l.X < middle - 4 ? 0 : 1))
            {
                var left = column.Min(l => l.X);
                foreach (var line in column)
                    yield return new L(line.X, line.X - left, line.Words.Select(Word).Where(w => w.Text.Length > 0).ToList(), n);
            }
        }
    }

    static W Word(Word word)
    {
        var letter = word.Letters.FirstOrDefault();
        var font = letter?.FontName ?? "";
        var plus = font.IndexOf('+');
        var face = plus >= 0 ? font[(plus + 1)..] : font;
        var bold = face.Contains("Bold") || face.Contains("SemiBold");
        var italic = face.Contains("Italic");
        return new W(word.Text, bold, italic, face, Math.Round(letter?.PointSize ?? 0, 1));
    }

    // ========================================
    // TEXT, WITH ITS BOLD AND ITALIC
    // ========================================

    /// <summary>Gathers words into spans, a space between words and none across a hyphen broken at a line's end.</summary>
    sealed class Spans
    {
        public readonly List<StatSpan> List = new();
        bool _brokenHyphen;

        public void Add(W word, bool forceBold = false) => Add(word.Text, word.Bold || forceBold, word.Italic);

        public void Add(string text, bool bold, bool italic)
        {
            var space = List.Count > 0 && !_brokenHyphen ? " " : "";
            _brokenHyphen = false;
            if (List.Count > 0 && List[^1].Bold == bold && List[^1].Italic == italic)
                List[^1] = List[^1] with { Text = List[^1].Text + space + text };
            else
            {
                // The space between words goes with the plainer span, so a bold label keeps its own.
                if (space.Length > 0 && List.Count > 0) List[^1] = List[^1] with { Text = List[^1].Text + space };
                List.Add(new StatSpan(text, bold, italic));
            }
        }

        /// <summary>At a line's end: a word broken with a hyphen there joins the next line's first.</summary>
        public void EndLine()
        {
            if (List.Count == 0) return;
            var last = List[^1].Text;
            if (last.Length > 2 && last[^1] == '-' && char.IsLetter(last[^2]))
            {
                List[^1] = List[^1] with { Text = last[..^1] };
                _brokenHyphen = true;
            }
        }

        public string Text => string.Concat(List.Select(s => s.Text));
        public bool Any => List.Count > 0;
    }

    static string Plain(IEnumerable<W> words)
    {
        var spans = new Spans();
        foreach (var w in words) spans.Add(w.Text, false, false);
        return spans.Text;
    }

    // ========================================
    // SPELLS, MAGIC ITEMS, CONDITIONS
    // ========================================

    /// <summary>
    /// Entries headed in 12-point GillSans, each read to the next heading: its
    /// italic line (a spell's level and school, an item's type and rarity) as
    /// its summary; then its paragraphs — a first-line indent, a bold label
    /// (Casting Time:), or a table row starting each.
    /// </summary>
    static IEnumerable<SrdEntry> Entries(IEnumerable<L> lines, bool summaryLine = true)
    {
        SrdEntry? entry = null;
        var paragraphs = new List<SrdParagraph>();
        var summary = new StringBuilder();
        var inSummary = false;
        Spans? current = null;
        var lastGill = false;

        SrdEntry? Finish()
        {
            if (entry == null) return null;
            if (current is { Any: true }) paragraphs.Add(new SrdParagraph(current.List.ToList()));
            var done = entry with { Summary = summary.ToString().Trim(), Paragraphs = paragraphs.ToList() };
            entry = null;
            return done;
        }

        foreach (var line in lines)
        {
            var heading = line.Words.All(w => w.GillHeavy) && line.First.Size >= 11.5;
            if (heading)
            {
                if (Finish() is { } done) yield return done;
                if (line.First.Size > 12.5) continue;   // a chapter's or section's title: no entry
                entry = new SrdEntry { Name = Plain(line.Words) };
                paragraphs = new List<SrdParagraph>();
                summary.Clear();
                inSummary = summaryLine;
                current = null;
                continue;
            }
            if (entry == null) continue;

            // The italic line under the name, which may run onto a second.
            if (inSummary && line.Words.All(w => w.Italic && !w.Gill))
            {
                summary.Append(summary.Length > 0 ? " " : "").Append(Plain(line.Words));
                continue;
            }
            inSummary = false;

            // A new paragraph: indented, or set in GillSans (a spell's labelled
            // property, a table's row, a sub-heading), or the body again after one.
            var newParagraph = current == null || line.Indent >= 4 || line.First.Gill || lastGill;
            if (newParagraph)
            {
                if (current is { Any: true }) paragraphs.Add(new SrdParagraph(current.List.ToList()));
                current = new Spans();
            }
            foreach (var w in line.Words) current!.Add(w);
            current!.EndLine();
            lastGill = line.First.Gill;
        }
        if (Finish() is { } last) yield return last;
    }

    // ========================================
    // MONSTERS
    // ========================================

    static readonly string[] Sizes = { "Tiny", "Small", "Medium", "Large", "Huge", "Gargantuan" };
    static readonly string[] Properties = { "Skills", "Vulnerabilities", "Resistances", "Immunities", "Gear", "Senses", "Languages", "CR" };
    static readonly string[] Sections = { "Traits", "Actions", "Bonus Actions", "Reactions", "Legendary Actions" };

    /// <summary>
    /// Monsters: each from its 15-point name to the next. The italic line
    /// under it, AC and Initiative, HP, Speed; the ability rows' numbers, nine
    /// to a row (score, modifier, save, three times), a save other than the
    /// modifier being a proficiency; the bold-labelled properties; then the
    /// sections, each entry beginning with its bold-italic name.
    /// </summary>
    static IEnumerable<SrdEntry> Monsters(IEnumerable<L> lines)
    {
        var block = new List<L>();
        foreach (var line in lines)
        {
            var name = line.Words.All(w => w.GillHeavy) && line.First.Size is > 14 and < 16;
            var group = line.Words.All(w => w.GillHeavy) && line.First.Size > 16;
            if (name || group)
            {
                if (block.Count > 0 && Monster(block) is { } done) yield return done;
                block = name ? new List<L> { line } : new List<L>();
                continue;
            }
            if (block.Count > 0) block.Add(line);
        }
        if (block.Count > 0 && Monster(block) is { } last) yield return last;
    }

    static SrdEntry? Monster(List<L> lines)
    {
        var name = Plain(lines[0].Words);
        if (lines.Count < 6) { Problems.Add($"{name}: too short to be a stat block"); return null; }

        // The italic line: sizes, then type, a comma, alignment.
        var k = 1;
        var subtitle = new StringBuilder();
        while (k < lines.Count && lines[k].Words.All(w => w.Italic))
            subtitle.Append(subtitle.Length > 0 ? " " : "").Append(Plain(lines[k++].Words));
        var sub = subtitle.ToString();
        var comma = sub.LastIndexOf(',');
        var front = comma > 0 ? sub[..comma] : sub;
        var words = front.Split(' ');
        var sizeWords = words.TakeWhile(w => Sizes.Contains(w) || w == "or").ToList();
        var size = string.Join(" ", sizeWords);
        var type = string.Join(" ", words.Skip(sizeWords.Count));
        var alignment = comma > 0 ? sub[(comma + 1)..].Trim() : "Unaligned";
        if (size.Length == 0) Problems.Add($"{name}: no size in \"{sub}\"");

        var block = new StatBlockContent
        {
            Name = name, Size = size.Length > 0 ? size : "Medium", Type = type, Alignment = alignment,
            Skills = "", Senses = "", Languages = "", Gear = "", HitDice = "", Speed = "",
        };

        // AC, HP and Speed, then the properties: a bold label and its value, running on over unlabelled lines.
        var props = new Dictionary<string, StringBuilder>();
        string? labelled = null;
        var abilityNumbers = new List<int>();
        var at = k;
        for (; at < lines.Count; at++)
        {
            var line = lines[at];
            if (line.First.Gill && !line.First.Bold && line.First.Size >= 11.5 && Sections.Contains(Plain(line.Words))) break;   // the first section
            if (line.First.Gill && line.First.Size < 7) continue;   // MOD SAVE
            if (line.Words.Any(w => w.Face.Contains("-SC")))
            {
                // An ability row: its numbers, in the plain GillSans.
                foreach (var w in line.Words.Where(w => w.Gill && !w.Face.Contains("-SC")))
                    if (int.TryParse(w.Text.Replace(StatBlockContent.Minus, '-').TrimStart('+'), out var number)) abilityNumbers.Add(number);
                labelled = null;
                continue;
            }
            var lead = line.Words.TakeWhile(w => w.Bold && !w.Italic).ToList();
            if (lead.Count > 0)
            {
                labelled = string.Join(" ", lead.Select(w => w.Text));
                // AC and Initiative share a line, each bold-labelled.
                if (labelled == "AC")
                {
                    var rest = line.Words.Skip(1).ToList();
                    var initiative = rest.FindIndex(w => w.Bold && w.Text == "Initiative");
                    props["AC"] = new StringBuilder(Plain(initiative >= 0 ? rest.Take(initiative) : rest));
                    if (initiative >= 0) props["Initiative"] = new StringBuilder(Plain(rest.Skip(initiative + 1)));
                    labelled = null;
                    continue;
                }
                props[labelled] = new StringBuilder(Plain(line.Words.Skip(lead.Count)));
                continue;
            }
            if (labelled != null)
            {
                var value = props[labelled];
                if (value.Length > 1 && value[^1] == '-' && char.IsLetter(value[^2])) value.Length--;
                else value.Append(' ');
                value.Append(Plain(line.Words));
            }
        }

        string Prop(string label) => props.TryGetValue(label, out var v) ? v.ToString().Trim() : "";
        int Number(string text, int fallback) => Regex.Match(text, @"-?\d+") is { Success: true } m ? int.Parse(m.Value, CultureInfo.InvariantCulture) : fallback;

        var hp = Prop("HP");
        var dice = Regex.Match(hp, @"\(([^)]*)\)");
        var cr = Prop("CR");
        var lair = Regex.Match(cr, @"or ([\d,]+) in lair");
        block = block with
        {
            ArmorClass = Number(Prop("AC"), 10),
            HitPoints = Number(hp, 1),
            HitDice = dice.Success ? dice.Groups[1].Value.Trim() : "",
            Speed = Prop("Speed"),
            Skills = Prop("Skills"), Vulnerabilities = Prop("Vulnerabilities"), Resistances = Prop("Resistances"),
            Immunities = Prop("Immunities"), Gear = Prop("Gear"), Senses = Prop("Senses"), Languages = Prop("Languages"),
            ChallengeRating = cr.Split(' ', 2)[0],
            LairExperience = lair.Success ? int.Parse(lair.Groups[1].Value.Replace(",", ""), CultureInfo.InvariantCulture) : null,
        };
        if (!StatBlockContent.Ratings.Contains(block.ChallengeRating)) Problems.Add($"{name}: challenge rating \"{cr}\"");

        // The abilities: score, modifier, save for each, in the order Str Dex Con, Int Wis Cha.
        if (abilityNumbers.Count == 18)
        {
            int Score(int a) => abilityNumbers[a * 3];
            block = block with { Str = Score(0), Dex = Score(1), Con = Score(2), Int = Score(3), Wis = Score(4), Cha = Score(5) };
            var saves = new List<Ability>();
            foreach (var ability in Enum.GetValues<Ability>())
            {
                var (mod, save) = (abilityNumbers[(int)ability * 3 + 1], abilityNumbers[(int)ability * 3 + 2]);
                if (mod != StatBlockContent.Modifier(block.Score(ability))) Problems.Add($"{name}: {ability} modifier {mod} does not follow from {block.Score(ability)}");
                if (save != mod)
                {
                    saves.Add(ability);
                    if (save != mod + block.ProficiencyBonus) Problems.Add($"{name}: {ability} save {save} is not modifier + PB");
                }
            }
            block = block with { SaveProficiencies = saves };
        }
        else Problems.Add($"{name}: {abilityNumbers.Count} ability numbers");

        // Initiative: kept only where it is not the Dexterity modifier.
        var initiativeText = Prop("Initiative");
        if (initiativeText.Length > 0)
        {
            var bonus = Number(initiativeText.Replace(StatBlockContent.Minus, '-').Replace("+", ""), 0);
            if (bonus != StatBlockContent.Modifier(block.Dex)) block = block with { Initiative = bonus };
        }

        // The sections: entries, each from its bold-italic name; the legendary actions' italic intro.
        var sections = Sections.ToDictionary(s => s, _ => new List<StatEntry>());
        string? section = null;
        string? entryName = null;
        Spans? text = null;
        var intro = new StringBuilder();
        void Close()
        {
            if (section != null && text != null) sections[section].Add(new StatEntry(entryName ?? "", text.Text.Trim()));
            text = null;
            entryName = null;
        }
        for (; at < lines.Count; at++)
        {
            var line = lines[at];
            var headingText = Plain(line.Words);
            if (line.First.Gill && line.First.Size >= 11.5 && Sections.Contains(headingText))
            {
                Close();
                section = headingText;
                continue;
            }
            if (section == null) continue;
            if (section == "Legendary Actions" && sections[section].Count == 0 && text == null && line.Words.All(w => w.Italic && !w.Bold))
            {
                intro.Append(intro.Length > 0 && intro[^1] != '-' ? " " : "").Append(Plain(line.Words));
                if (intro[^1] == '-' && intro.Length > 1 && char.IsLetter(intro[^2])) { }
                continue;
            }
            var lead = line.Words.TakeWhile(w => w.Bold && w.Italic).ToList();
            if (lead.Count > 0 && line.Indent < 4)
            {
                Close();
                entryName = Plain(lead).TrimEnd('.');
                text = new Spans();
                foreach (var w in line.Words.Skip(lead.Count)) text.Add(w.Text, false, false);
                text.EndLine();
                continue;
            }
            text ??= new Spans();
            foreach (var w in line.Words) text.Add(w.Text, false, false);
            text.EndLine();
        }
        Close();

        block = block with
        {
            Traits = sections["Traits"], Actions = sections["Actions"], BonusActions = sections["Bonus Actions"],
            Reactions = sections["Reactions"], LegendaryActions = sections["Legendary Actions"],
            LegendaryIntro = Regex.Replace(intro.ToString(), @"(\p{L})- (\p{Ll})", "$1$2"),
        };
        if (block.Actions.Count == 0) Problems.Add($"{name}: no actions");

        return new SrdEntry
        {
            Kind = SrdKind.Monster, Name = name,
            Summary = $"{block.Size} {block.Type}, CR {block.ChallengeRating}",
            Monster = block,
        };
    }
}
