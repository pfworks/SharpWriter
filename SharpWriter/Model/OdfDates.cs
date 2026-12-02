using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace SharpWriter.Model;

/// <summary>
/// Word's date-time pictures as ODF's data styles and back (Phase 56):
/// "dddd, MMMM d, yyyy" is number:day-of-week long, a comma and space,
/// number:month textual long, number:day, number:year long; "h:mm AM/PM" has
/// number:am-pm, which makes its hours twelve. As Word writes them in a .odt.
/// </summary>
public static class OdfDates
{
    private static readonly XNamespace Number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
    private static readonly XNamespace StyleNs = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";

    public static XNamespace Namespace => Number;

    /// <summary>A picture's parts: a letter and how many of it, "am/pm", or text as it is.</summary>
    private static IEnumerable<(char Letter, int Count, string Text)> Parts(string picture)
    {
        for (var i = 0; i < picture.Length;)
        {
            var c = picture[i];
            if (c == '\'')
            {
                var close = picture.IndexOf('\'', i + 1);
                if (close < 0) { yield return ('\0', 0, picture[(i + 1)..]); yield break; }
                yield return ('\0', 0, picture[(i + 1)..close]);
                i = close + 1;
                continue;
            }
            if (string.Compare(picture, i, "am/pm", 0, 5, StringComparison.OrdinalIgnoreCase) == 0) { yield return ('a', 1, ""); i += 5; continue; }
            var letter = c is 'M' or 'm' or 'H' or 'h' ? c : char.ToLowerInvariant(c);
            if (letter is not ('M' or 'm' or 'H' or 'h' or 'd' or 'y' or 's')) { yield return ('\0', 0, c.ToString()); i++; continue; }
            var count = 0;
            while (i < picture.Length && (letter is 'M' or 'm' or 'H' or 'h' ? picture[i] == letter : char.ToLowerInvariant(picture[i]) == letter)) { count++; i++; }
            yield return (letter, count, "");
        }
    }

    /// <summary>A picture as an ODF date style (or a time style, with no date in it), named <paramref name="name"/>.</summary>
    public static XElement Style(string name, string picture)
    {
        var parts = Parts(picture).ToList();
        var dateless = parts.All(p => p.Letter is '\0' or 'h' or 'H' or 'm' or 's' or 'a');
        var element = new XElement(Number + (dateless ? "time-style" : "date-style"), new XAttribute(StyleNs + "name", name));
        XAttribute Long(bool on) => new(Number + "style", on ? "long" : "short");
        foreach (var (letter, count, text) in parts)
        {
            element.Add(letter switch
            {
                'd' when count >= 4 => new XElement(Number + "day-of-week", Long(true)),
                'd' when count == 3 => new XElement(Number + "day-of-week", Long(false)),
                'd' => new XElement(Number + "day", Long(count == 2)),
                'M' when count >= 3 => new XElement(Number + "month", new XAttribute(Number + "textual", "true"), Long(count >= 4)),
                'M' => new XElement(Number + "month", Long(count == 2)),
                'y' => new XElement(Number + "year", Long(count >= 3)),
                'h' or 'H' => new XElement(Number + "hours", Long(count >= 2)),
                'm' => new XElement(Number + "minutes", Long(count >= 2)),
                's' => new XElement(Number + "seconds", Long(count >= 2)),
                'a' => new XElement(Number + "am-pm"),
                _ => new XElement(Number + "text", text),
            });
        }
        return element;
    }

    /// <summary>An ODF date or time style as a Word picture; null when it is neither.</summary>
    public static string? Picture(XElement? style)
    {
        if (style == null || style.Name.Namespace != Number || style.Name.LocalName is not ("date-style" or "time-style")) return null;
        var twelve = style.Elements(Number + "am-pm").Any();
        var sb = new StringBuilder();
        foreach (var part in style.Elements())
        {
            var isLong = (string?)part.Attribute(Number + "style") == "long";
            sb.Append(part.Name.LocalName switch
            {
                "day-of-week" => isLong ? "dddd" : "ddd",
                "day" => isLong ? "dd" : "d",
                "month" => (string?)part.Attribute(Number + "textual") == "true" ? (isLong ? "MMMM" : "MMM") : (isLong ? "MM" : "M"),
                "year" => isLong ? "yyyy" : "yy",
                "hours" => twelve ? (isLong ? "hh" : "h") : (isLong ? "HH" : "H"),
                "minutes" => isLong ? "mm" : "m",
                "seconds" => isLong ? "ss" : "s",
                "am-pm" => "AM/PM",
                "text" => Quoted(part.Value),
                _ => "",
            });
        }
        return sb.Length > 0 ? sb.ToString() : null;
    }

    /// <summary>Text in a picture: letters a picture would read as parts are quoted.</summary>
    private static string Quoted(string text) => text.Any(c => "dDmMyYhHsS".Contains(c)) ? "'" + text + "'" : text;
}
