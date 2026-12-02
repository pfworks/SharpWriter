// Reads Word's table style definitions from the XML of a document in which
// hidden Word applied each of its styles (WordOpenXML, a flat package), keeps
// the 105 its gallery offers, in its order, and writes them as #Writer's
// derived data: each style's rules, fills and emphasis, colours as Word
// resolved them for the Office theme.
//
//   dotnet run --project tools/tablestyles -- <table-styles.xml> SharpWriter/Assets/table-styles.json

using System.Xml.Linq;
using SharpWriter.Model;

if (args.Length < 2) { Console.Error.WriteLine("usage: tablestyles <word-xml> <out.json>"); return 1; }
XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
var xml = XDocument.Load(args[0]);
var styles = xml.Descendants(w + "style").Where(s => (string?)s.Attribute(w + "type") == "table").ToList();

// Word's gallery, in its order: Table Grid, Table Grid Light, Plain Tables, Grid Tables, List Tables.
var names = new List<string> { "Table Grid", "Table Grid Light" };
names.AddRange(Enumerable.Range(1, 5).Select(n => $"Plain Table {n}"));
string[] kinds = { "1 Light", "2", "3", "4", "5 Dark", "6 Colorful", "7 Colorful" };
foreach (var family in new[] { "Grid Table", "List Table" })
    foreach (var kind in kinds)
    {
        names.Add($"{family} {kind}");
        names.AddRange(Enumerable.Range(1, 6).Select(a => $"{family} {kind} - Accent {a}"));
    }

var found = new List<TableStyleDefinition>();
foreach (var name in names)
{
    // Word names Table Grid Light "Grid Table Light" in its XML.
    var xmlName = name == "Table Grid Light" ? "Grid Table Light" : name;
    var element = styles.FirstOrDefault(s => TableStyles.Same((string?)s.Element(w + "name")?.Attribute(w + "val") ?? "", xmlName));
    if (element == null) { Console.Error.WriteLine($"missing: {name}"); continue; }
    found.Add(TableStyles.Parse(element) with { Name = name });
}
using (var output = File.Create(args[1])) TableStyles.Serialize(found, output);
Console.WriteLine($"{found.Count} of {names.Count} styles -> {args[1]} ({new FileInfo(args[1]).Length / 1024} KB)");
return found.Count == names.Count ? 0 : 1;
