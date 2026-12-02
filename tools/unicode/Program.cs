// Builds SharpWriter/Assets/unicode-names.txt.gz, the symbol picker's names and
// blocks, from the Unicode Character Database:
//
//   dotnet run --project tools/unicode -- <folder with UnicodeData.txt, Blocks.txt, ReadMe.txt>
//
// Download those three from https://www.unicode.org/Public/UCD/latest/ucd/.
// They are Unicode, Inc.'s, under the Unicode License V3 (see
// THIRD-PARTY-NOTICES.txt); only the output is kept in the repository.
//
// The output is text, gzipped, one line each:
//   # a comment (the version)
//   @0000 007F Basic Latin                 a block
//   2190 Sm LEFTWARDS ARROW|LEFT ARROW     a character, its category, name, and Unicode 1.0 name when it differs
//   4E00..9FFF Lo CJK UNIFIED IDEOGRAPH-   a range named by its code: the name is the prefix and the hex
// Hangul syllables are named one by one, by the algorithm in the standard (3.12).
// Controls, surrogates and the supplementary private use planes are left out:
// none is a character to insert.

using System.Globalization;
using System.IO.Compression;
using System.Text;
using SharpWriter.Model;

if (args.Length != 1 || !File.Exists(Path.Combine(args[0], "UnicodeData.txt")) || !File.Exists(Path.Combine(args[0], "Blocks.txt")))
{
    Console.Error.WriteLine("usage: dotnet run --project tools/unicode -- <folder with UnicodeData.txt and Blocks.txt>");
    return 1;
}

var folder = args[0];
var version = File.Exists(Path.Combine(folder, "ReadMe.txt"))
    ? System.Text.RegularExpressions.Regex.Match(File.ReadAllText(Path.Combine(folder, "ReadMe.txt")), @"version (\d+\.\d+\.\d+)").Groups[1].Value
    : "";
var output = new StringBuilder();
output.Append("# Unicode ").Append(version).Append(", from the Unicode Character Database. Unicode License V3: see THIRD-PARTY-NOTICES.txt.\n");

foreach (var line in File.ReadLines(Path.Combine(folder, "Blocks.txt")))
{
    if (line.Length == 0 || line[0] == '#') continue;
    // 0000..007F; Basic Latin
    var parts = line.Split(';');
    var range = parts[0].Split("..");
    output.Append('@').Append(range[0]).Append(' ').Append(range[1]).Append(' ').Append(parts[1].Trim()).Append('\n');
}

int characters = 0, ranges = 0;
string? rangeStart = null;
foreach (var line in File.ReadLines(Path.Combine(folder, "UnicodeData.txt")))
{
    var f = line.Split(';');
    var code = f[0];
    var name = f[1];
    var category = f[2];
    var oldName = f[10];

    if (name.EndsWith(", First>"))
    {
        rangeStart = code;
        continue;
    }
    if (name.EndsWith(", Last>"))
    {
        var label = name[1..name.IndexOf(',')];
        var start = int.Parse(rangeStart!, NumberStyles.HexNumber);
        var end = int.Parse(code, NumberStyles.HexNumber);
        rangeStart = null;
        if (category is "Cs") continue;                                   // surrogates
        if (category is "Co" && start > 0xFFFF) continue;                 // planes 15 and 16
        if (label.StartsWith("Hangul Syllable"))
        {
            for (var c = start; c <= end; c++) { output.Append($"{c:X4} Lo {HangulName(c)}\n"); characters++; }
            continue;
        }
        output.Append($"{start:X4}..{end:X4} {category} {RangePrefix(label)}\n");
        ranges++;
        continue;
    }
    if (category == "Cc") continue;                                       // controls

    output.Append(code).Append(' ').Append(category).Append(' ').Append(name);
    if (oldName.Length > 0 && oldName != name) output.Append('|').Append(oldName);
    output.Append('\n');
    characters++;
}

var root = RepoRoot();
var path = Path.Combine(root, "SharpWriter", "Assets", "unicode-names.txt.gz");
var bytes = Encoding.UTF8.GetBytes(output.ToString());
using (var file = File.Create(path))
using (var gzip = new GZipStream(file, CompressionLevel.SmallestSize))
    gzip.Write(bytes);
Console.WriteLine($"wrote {path}: {characters} characters, {ranges} ranges, {bytes.Length / 1024} KB of text, {new FileInfo(path).Length / 1024} KB gzipped");

// Read back as the app does, and check a few.
var catalog = UnicodeCatalog.Load(File.OpenRead(path));
foreach (var (cp, expected) in new[] { (0x2192, "RIGHTWARDS ARROW"), (0x4E00, "CJK UNIFIED IDEOGRAPH-4E00"), (0xAC00, "HANGUL SYLLABLE GA"), (0xD7A3, "HANGUL SYLLABLE HIH"), (0x1F600, "GRINNING FACE") })
{
    var got = catalog.NameOf(cp);
    Console.WriteLine($"  U+{cp:X4} {got}{(got == expected ? "" : "   EXPECTED " + expected)}");
    if (got != expected) return 2;
}
Console.WriteLine($"  {catalog.Blocks.Count} blocks; 'arrow' finds {catalog.Search("arrow", 10000).Count}");
return 0;

// Unicode 3.12: a precomposed Hangul syllable's name from its jamo.
static string HangulName(int c)
{
    string[] lead = { "G", "GG", "N", "D", "DD", "R", "M", "B", "BB", "S", "SS", "", "J", "JJ", "C", "K", "T", "P", "H" };
    string[] vowel = { "A", "AE", "YA", "YAE", "EO", "E", "YEO", "YE", "O", "WA", "WAE", "OE", "YO", "U", "WEO", "WE", "WI", "YU", "EU", "YI", "I" };
    string[] tail = { "", "G", "GG", "GS", "N", "NJ", "NH", "D", "L", "LG", "LM", "LB", "LS", "LT", "LP", "LH", "M", "B", "BS", "S", "SS", "NG", "J", "C", "K", "T", "P", "H" };
    var s = c - 0xAC00;
    return "HANGUL SYLLABLE " + lead[s / (21 * 28)] + vowel[s % (21 * 28) / 28] + tail[s % 28];
}

// The name a range's characters carry, before their code: "CJK Ideograph Extension B" is CJK UNIFIED IDEOGRAPH-.
static string RangePrefix(string label)
{
    if (label.StartsWith("CJK Ideograph")) return "CJK UNIFIED IDEOGRAPH-";
    if (label.StartsWith("Tangut Ideograph")) return "TANGUT IDEOGRAPH-";
    if (label.Contains("Private Use")) return "PRIVATE USE-";
    var words = System.Text.RegularExpressions.Regex.Replace(label, @"\s+(Supplement|Extension \w+)$", "");
    return words.ToUpperInvariant() + "-";
}

static string RepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir != null && !File.Exists(Path.Combine(dir.FullName, "SharpWriter", "SharpWriter.csproj"))) dir = dir.Parent;
    return dir?.FullName ?? throw new InvalidOperationException("Not inside the repository.");
}
