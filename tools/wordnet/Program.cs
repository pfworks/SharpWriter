// Builds SharpWriter/Assets/thesaurus-en.gz, the thesaurus's data (Phase 59),
// from Princeton WordNet 3.0's database: dotnet run --project tools/wordnet -- <WordNet dict folder>
//
// What it keeps, as text, one record a line (Model/Thesaurus.cs reads it):
//   S  pos  words|...  similar,...  broader,...  gloss      a synset, numbered by its line among the S lines
//   W  lemma  pos  synsets,...  antonyms|...  tagged        a word's meanings, most used first, and how often tagged
//   X  pos  form  base                                      an irregular form (ran: run)
// "similar" are an adjective's similar-to and also-see synsets, a verb's also-see;
// "broader" a noun's or verb's hypernyms, offered when a meaning has few words of its own.
using System.IO.Compression;
using System.Text;

if (args.Length < 1 || !Directory.Exists(args[0]))
{
    Console.Error.WriteLine("usage: wordnet <WordNet 3.0 dict folder> [output]");
    return 1;
}
var dict = args[0];
var output = args.Length > 1 ? args[1] : Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "SharpWriter", "Assets", "thesaurus-en.gz");

var files = new[] { ("noun", 'n'), ("verb", 'v'), ("adj", 'a'), ("adv", 'r') };
var synsets = new List<Synset>();
var byKey = new Dictionary<(char, long), Synset>();

foreach (var (file, pos) in files)
    foreach (var line in File.ReadLines(Path.Combine(dict, "data." + file)))
    {
        if (line.StartsWith("  ")) continue;   // the licence at the top
        var bar = line.IndexOf(" | ", StringComparison.Ordinal);
        var f = line[..(bar < 0 ? line.Length : bar)].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var s = new Synset { Offset = long.Parse(f[0]), Pos = pos, Satellite = f[2] == "s", Number = synsets.Count };
        var count = Convert.ToInt32(f[3], 16);
        var k = 4;
        for (var i = 0; i < count; i++, k += 2) s.Words.Add(Word(f[k]));
        var pointers = int.Parse(f[k++]);
        for (var i = 0; i < pointers; i++, k += 4)
            s.Pointers.Add((f[k], long.Parse(f[k + 1]), f[k + 2][0] == 's' ? 'a' : f[k + 2][0], Convert.ToInt32(f[k + 3][..2], 16), Convert.ToInt32(f[k + 3][2..], 16)));
        s.Gloss = bar < 0 ? "" : Gloss(line[(bar + 3)..]);
        synsets.Add(s);
        byKey[(pos, s.Offset)] = s;
    }

// Each synset's words most used first, by how often each was tagged in that sense (index.sense),
// so a meaning is headed as Word heads it (begin: start, not get). Pointers keep WordNet's order.
var tags = new Dictionary<(char, long, string), int>();
foreach (var line in File.ReadLines(Path.Combine(dict, "index.sense")))
{
    var f = line.Split(' ');
    if (f.Length < 4) continue;
    var percent = f[0].IndexOf('%');
    var pos = f[0][percent + 1] switch { '1' => 'n', '2' => 'v', '4' => 'r', _ => 'a' };
    tags[(pos, long.Parse(f[1]), f[0][..percent].Replace('_', ' '))] = int.Parse(f[3]);
}
foreach (var s in synsets)
    s.Sorted = s.Words.Select((w, i) => (w, i, n: tags.TryGetValue((s.Pos, s.Offset, w.ToLowerInvariant()), out var n) ? n : 0))
                      .OrderByDescending(x => x.n).ThenBy(x => x.i).Select(x => x.w).ToList();

var sb = new StringBuilder();
foreach (var notice in File.ReadLines(Path.Combine(dict, "data.noun")).TakeWhile(l => l.StartsWith("  ")))
    sb.Append("# ").AppendLine(System.Text.RegularExpressions.Regex.Replace(notice, @"^\s*\d+ ?", "").TrimEnd());

foreach (var s in synsets)
{
    // Also-see first, then similar-to: a head adjective's also-see words are the everyday ones
    // (happy: cheerful, contented, glad), its similar-to satellites the rarer (blissful, halcyon).
    var similar = s.Pointers.Where(p => s.Pos is 'a' or 'v' && p.Symbol == "^")
                            .Concat(s.Pointers.Where(p => s.Pos == 'a' && p.Symbol == "&"))
                            .Select(p => byKey[(p.Pos, p.Offset)].Number).Distinct();
    var broader = s.Pointers.Where(p => p.Symbol == "@" && s.Pos is 'n' or 'v').Select(p => byKey[(p.Pos, p.Offset)].Number).Distinct();
    sb.Append("S\t").Append(s.Pos).Append('\t').Append(string.Join("|", s.Sorted)).Append('\t')
      .Append(string.Join(",", similar)).Append('\t').Append(string.Join(",", broader)).Append('\t').AppendLine(s.Gloss);
}

foreach (var (file, pos) in files)
    foreach (var line in File.ReadLines(Path.Combine(dict, "index." + file)))
    {
        if (line.StartsWith("  ")) continue;
        var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var lemma = f[0].Replace('_', ' ');
        var count = int.Parse(f[2]);
        var tagged = int.Parse(f[4 + int.Parse(f[3]) + 1]);   // how often its senses were tagged in WordNet's corpus
        var offsets = f.Skip(f.Length - count).Select(long.Parse).ToList();
        var meanings = offsets.Select(o => byKey[(pos, o)]).ToList();
        // Antonyms are a word's own: a pointer from this word in its synset (or from the whole synset) to a word of another.
        var antonyms = new List<string>();
        foreach (var s in meanings)
        {
            var at = s.Words.FindIndex(w => w.Equals(lemma, StringComparison.OrdinalIgnoreCase)) + 1;
            foreach (var p in s.Pointers.Where(p => p.Symbol == "!" && (p.Source == 0 || p.Source == at)))
            {
                var target = byKey[(p.Pos, p.Offset)];
                var word = p.Target > 0 && p.Target <= target.Words.Count ? target.Words[p.Target - 1] : target.Words[0];
                if (!antonyms.Contains(word, StringComparer.OrdinalIgnoreCase)) antonyms.Add(word);
            }
        }
        sb.Append("W\t").Append(lemma).Append('\t').Append(pos).Append('\t').Append(string.Join(",", meanings.Select(m => m.Number)))
          .Append('\t').Append(string.Join("|", antonyms)).Append('\t').Append(tagged).AppendLine();
    }

foreach (var (file, pos) in files)
    foreach (var line in File.ReadLines(Path.Combine(dict, file + ".exc")))
    {
        var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (f.Length < 2) continue;
        foreach (var b in f.Skip(1)) sb.Append("X\t").Append(pos).Append('\t').Append(f[0].Replace('_', ' ')).Append('\t').AppendLine(b.Replace('_', ' '));
    }

Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
using (var file = File.Create(output))
using (var zip = new GZipStream(file, CompressionLevel.SmallestSize))
{
    var bytes = new UTF8Encoding(false).GetBytes(sb.ToString());
    zip.Write(bytes);
    Console.WriteLine($"{synsets.Count} synsets, {bytes.Length / 1024} KB of text");
}
Console.WriteLine($"wrote {Path.GetFullPath(output)} ({new FileInfo(output).Length / 1024} KB)");
return 0;

// A word as WordNet writes it: underscores for spaces, an adjective's (a), (p) or (ip) marker after it.
static string Word(string raw)
{
    var paren = raw.IndexOf('(');
    return (paren > 0 ? raw[..paren] : raw).Replace('_', ' ');
}

// A gloss's definition: before its quoted examples and its first semicolon, at most 80 characters.
static string Gloss(string gloss)
{
    var text = gloss;
    var quote = text.IndexOf('"');
    if (quote >= 0) text = text[..quote];
    var semi = text.IndexOf(';');
    if (semi >= 0) text = text[..semi];
    text = text.Trim().TrimEnd(';', ',').Trim();
    if (text.Length > 80) text = text[..text.LastIndexOf(' ', 79)] + "…";
    return text.Replace('\t', ' ');
}

sealed class Synset
{
    public long Offset;
    public char Pos;
    public bool Satellite;
    public int Number;
    public List<string> Words = new();
    public List<string> Sorted = new();
    public List<(string Symbol, long Offset, char Pos, int Source, int Target)> Pointers = new();
    public string Gloss = "";
}
