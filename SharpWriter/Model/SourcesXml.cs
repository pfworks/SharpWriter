using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

namespace SharpWriter.Model;

/// <summary>
/// A document's sources as Word keeps them: the b:Sources part of a .docx
/// (customXml/itemN.xml), whose StyleName is the bibliography style chosen
/// (Phase 58). RTF carries the same XML in #Writer's own group.
/// </summary>
public static class SourcesXml
{
    public static readonly XNamespace B = "http://schemas.openxmlformats.org/officeDocument/2006/bibliography";

    private static readonly (string Name, Func<Source, string> Get, Func<Source, string, Source> Set)[] Fields =
    {
        ("Title", s => s.Title, (s, v) => s with { Title = v }),
        ("Year", s => s.Year, (s, v) => s with { Year = v }),
        ("Month", s => s.Month, (s, v) => s with { Month = v }),
        ("Day", s => s.Day, (s, v) => s with { Day = v }),
        ("City", s => s.City, (s, v) => s with { City = v }),
        ("Publisher", s => s.Publisher, (s, v) => s with { Publisher = v }),
        ("JournalName", s => s.JournalName, (s, v) => s with { JournalName = v }),
        ("PeriodicalTitle", s => s.PeriodicalTitle, (s, v) => s with { PeriodicalTitle = v }),
        ("Volume", s => s.Volume, (s, v) => s with { Volume = v }),
        ("Issue", s => s.Issue, (s, v) => s with { Issue = v }),
        ("Pages", s => s.Pages, (s, v) => s with { Pages = v }),
        ("BookTitle", s => s.BookTitle, (s, v) => s with { BookTitle = v }),
        ("ConferenceName", s => s.ConferenceName, (s, v) => s with { ConferenceName = v }),
        ("InternetSiteTitle", s => s.InternetSiteTitle, (s, v) => s with { InternetSiteTitle = v }),
        ("URL", s => s.Url, (s, v) => s with { Url = v }),
        ("YearAccessed", s => s.YearAccessed, (s, v) => s with { YearAccessed = v }),
        ("MonthAccessed", s => s.MonthAccessed, (s, v) => s with { MonthAccessed = v }),
        ("DayAccessed", s => s.DayAccessed, (s, v) => s with { DayAccessed = v }),
        ("Edition", s => s.Edition, (s, v) => s with { Edition = v }),
    };

    /// <summary>
    /// The sources' XML from Word's RTF {\*\datastore}: its custom XML parts
    /// kept in a compound file, in hex. A part of a few kilobytes lies whole
    /// in it, so the sources are found by their tags; null when they are not.
    /// </summary>
    public static string? FromDataStore(string hex)
    {
        var digits = new System.Text.StringBuilder(hex.Length);
        foreach (var c in hex) if (Uri.IsHexDigit(c)) digits.Append(c);
        var bytes = new byte[digits.Length / 2];
        for (var i = 0; i < bytes.Length; i++) bytes[i] = Convert.ToByte(digits.ToString(i * 2, 2), 16);
        // Its compound file read properly: the item that is the sources.
        var compound = bytes.AsSpan().IndexOf(CompoundSignature);
        if (compound >= 0 && CompoundFile.Read(bytes[compound..]) is { } streams)
            foreach (var (path, item) in streams)
            {
                if (!path.EndsWith("/Item", StringComparison.OrdinalIgnoreCase)) continue;
                var xml = System.Text.Encoding.UTF8.GetString(item).TrimStart((char)0xFEFF);
                try { if (XDocument.Parse(xml).Root is { } root && IsSources(root)) return root.ToString(SaveOptions.DisableFormatting); }
                catch (System.Xml.XmlException) { /* not whole: found by its tags below */ }
            }
        // Else, by its tags, should the file be one this reads amiss.
        var text = System.Text.Encoding.UTF8.GetString(bytes);
        var start = text.IndexOf("<b:Sources", StringComparison.Ordinal);
        var end = text.IndexOf("</b:Sources>", StringComparison.Ordinal);
        return start >= 0 && end > start ? text[start..(end + "</b:Sources>".Length)] : null;
    }

    private static readonly byte[] CompoundSignature = { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 };

    /// <summary>The root of Word's custom XML store's compound file: its class.</summary>
    private static readonly Guid DataStoreClass = new("88D96A0C-F192-11D4-A65F-0040963251E5");

    /// <summary>
    /// Word's RTF {\*\datastore} for the sources: an OLE object, as Word's, whose
    /// data is a compound file holding the sources part as MsoDataStore's one
    /// item, with its properties naming the bibliography schema.
    /// </summary>
    public static byte[] DataStore(IReadOnlyList<Source> sources, CitationStyle style, IEnumerable<string>? citedInOrder = null)
    {
        var id = Guid.NewGuid();
        var item = System.Text.Encoding.UTF8.GetBytes("<?xml version=\"1.0\" standalone=\"no\"?>" + Write(sources, style, citedInOrder).ToString(SaveOptions.DisableFormatting));
        var properties = System.Text.Encoding.UTF8.GetBytes(
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"no\"?>\r\n<ds:datastoreItem ds:itemID=\"{" + id.ToString().ToUpperInvariant() +
            "}\" xmlns:ds=\"http://schemas.openxmlformats.org/officeDocument/2006/customXml\"><ds:schemaRefs><ds:schemaRef ds:uri=\"" + B.NamespaceName + "\"/></ds:schemaRefs></ds:datastoreItem>");
        // A storage name of letters from the item's id, 24 long as Word's are.
        var name = new string(id.ToByteArray().Concat(new byte[8]).Take(24).Select((b, i) => (char)('A' + (b + i) % 26)).ToArray());
        var file = CompoundFile.Write(new[] { ("MsoDataStore/" + name + "/Item", item), ("MsoDataStore/" + name + "/\u0003Properties", properties) }, DataStoreClass);

        var store = new List<byte>();
        store.AddRange(BitConverter.GetBytes(0x0501u));   // an OLE 1 object: embedded
        store.AddRange(BitConverter.GetBytes(2u));
        var className = System.Text.Encoding.ASCII.GetBytes("Msxml2.SAXXMLReader.6.0\0");
        store.AddRange(BitConverter.GetBytes((uint)className.Length));
        store.AddRange(className);
        store.AddRange(BitConverter.GetBytes(0u));        // no topic
        store.AddRange(BitConverter.GetBytes(0u));        // no item
        store.AddRange(BitConverter.GetBytes((uint)file.Length));
        store.AddRange(file);
        store.AddRange(BitConverter.GetBytes(0x0501u));   // and no picture of it
        store.AddRange(BitConverter.GetBytes(0u));
        return store.ToArray();
    }

    /// <summary>Whether an XML part is a sources part.</summary>
    public static bool IsSources(XElement? root) => root?.Name == B + "Sources";

    /// <summary>The sources of a b:Sources part, in its order, and its style (null when none, or one #Writer lacks).</summary>
    public static (List<Source> Sources, CitationStyle? Style) Read(XElement root)
    {
        var sources = new List<Source>();
        foreach (var x in root.Elements(B + "Source"))
        {
            var tag = (string?)x.Element(B + "Tag") ?? "";
            if (tag.Length == 0) continue;
            var source = new Source
            {
                Tag = tag,
                Type = Enum.TryParse<SourceType>((string?)x.Element(B + "SourceType"), out var type) ? type : SourceType.Book,
            };
            foreach (var (name, _, set) in Fields)
                if (x.Element(B + name) is { } e) source = set(source, e.Value.Trim());
            var author = x.Element(B + "Author");
            source = source with
            {
                Authors = People(author?.Element(B + "Author")),
                Corporate = ((string?)author?.Element(B + "Author")?.Element(B + "Corporate") ?? "").Trim(),
                Editors = People(author?.Element(B + "Editor")),
            };
            sources.Add(source);
        }
        var style = Citations.FromWord((string?)root.Attribute("StyleName")) ?? Citations.FromWord((string?)root.Attribute("SelectedStyle"));
        return (sources, style);
    }

    private static List<Person> People(XElement? role) =>
        role?.Element(B + "NameList")?.Elements(B + "Person")
            .Select(p => new Person(((string?)p.Element(B + "Last") ?? "").Trim(), ((string?)p.Element(B + "First") ?? "").Trim(), ((string?)p.Element(B + "Middle") ?? "").Trim()))
            .Where(p => p.Last.Length > 0 || p.First.Length > 0).ToList() ?? new List<Person>();

    /// <summary>The sources as a b:Sources part Word reads; <paramref name="citedInOrder"/> gives Word's RefOrder.</summary>
    public static XElement Write(IReadOnlyList<Source> sources, CitationStyle style, IEnumerable<string>? citedInOrder = null)
    {
        var order = Citations.Numbers(sources, citedInOrder ?? Array.Empty<string>());
        var root = new XElement(B + "Sources", new XAttribute(XNamespace.Xmlns + "b", B.NamespaceName),
            new XAttribute("SelectedStyle", Citations.WordFile(style)), new XAttribute("StyleName", Citations.WordName(style)));
        foreach (var s in sources)
        {
            var x = new XElement(B + "Source", new XElement(B + "Tag", s.Tag), new XElement(B + "SourceType", s.Type.ToString()));
            if (s.HasAuthor || s.Editors.Count > 0)
            {
                var author = new XElement(B + "Author");
                if (s.Authors.Count > 0) author.Add(new XElement(B + "Author", NameList(s.Authors)));
                else if (s.Corporate.Length > 0) author.Add(new XElement(B + "Author", new XElement(B + "Corporate", s.Corporate)));
                if (s.Editors.Count > 0) author.Add(new XElement(B + "Editor", NameList(s.Editors)));
                x.Add(author);
            }
            foreach (var (name, get, _) in Fields)
                if (get(s) is { Length: > 0 } v) x.Add(new XElement(B + name, v));
            if (order.TryGetValue(s.Tag, out var n)) x.Add(new XElement(B + "RefOrder", n));
            root.Add(x);
        }
        return root;
    }

    private static XElement NameList(IEnumerable<Person> people) =>
        new(B + "NameList", people.Select(p => new XElement(B + "Person",
            new XElement(B + "Last", p.Last),
            p.First.Length > 0 ? new XElement(B + "First", p.First) : null,
            p.Middle.Length > 0 ? new XElement(B + "Middle", p.Middle) : null)));
}
