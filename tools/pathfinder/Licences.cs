using System.Text;

namespace pathfinder;

/// <summary>The licences' texts and notices, from the files downloaded with the data.</summary>
internal static class Licences
{
    /// <summary>
    /// The Open Game License 1.0a's own text, sections 1 to 14 and section
    /// 15's heading, a paragraph each ("# " before the title): from the pf1
    /// system's copy, the copyright notices that follow it there left out.
    /// </summary>
    public static IReadOnlyList<string> OglText(string path)
    {
        var lines = File.ReadAllLines(path, Encoding.UTF8).Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        var fifteen = lines.FindIndex(l => l.StartsWith("15. COPYRIGHT NOTICE", StringComparison.Ordinal));
        if (fifteen < 0) throw new InvalidDataException("The OGL text has no section 15.");
        var text = new List<string> { "# " + lines[0] };
        text.AddRange(lines.Skip(1).Take(fifteen - 1));
        text.Add("# 15. COPYRIGHT NOTICE");
        return text;
    }

    /// <summary>
    /// A second-edition book's notice from the Archives of Nethys licence page:
    /// its own line ("Pathfinder Bestiary (Second Edition) © 2019, Paizo Inc.;
    /// Authors: …"); null when the page has none.
    /// </summary>
    public static string? Pf2Notice(string[] aon, string title)
    {
        var lines = aon.Select(l => System.Text.RegularExpressions.Regex.Replace(l.Replace("_**", ""), @" {2,}", " ")).ToList();
        var bare = title.StartsWith("Pathfinder ", StringComparison.Ordinal) ? title["Pathfinder ".Length..] : title;
        var forms = new[] { title, title + " (Second Edition)", title.Replace("'", "’"), bare }.Select(f => f + " ©").ToList();

        // Best, a line that is the notice; else one that ends with it, after another book's.
        foreach (var form in forms)
            if (lines.FirstOrDefault(l => l.StartsWith(form, StringComparison.Ordinal)) is { } line) return line;
        foreach (var form in forms.Take(3))
            foreach (var line in lines)
                if (line.IndexOf(" " + form, StringComparison.Ordinal) is var at and > 0) return line[(at + 1)..];
        return null;
    }

    /// <summary>Whether a book's content is under ORC: the remastered books are, Rage of Elements (2023) is under the OGL.</summary>
    public static bool IsOrc(string book, bool remaster) => remaster && book != "Pathfinder Rage of Elements";
}
