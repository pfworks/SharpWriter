using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SharpWriter.Model;

/// <summary>
/// Hyperlinks: text whose format carries an address (<see cref="CharacterFormat.Link"/>).
/// Neighbouring characters with the same address, in one paragraph, are one
/// link. The rules here are Word's: an address typed bare is given its
/// scheme, typing at a link's edge is not part of it, and only web and mail
/// addresses are followed.
/// </summary>
public static class Hyperlinks
{
    /// <summary>Word's colour for a link.</summary>
    public const string LinkColour = "#0563C1";

    /// <summary>
    /// A link's text read from a file that could only say how it looked (RTF):
    /// the link colour and underline are the link's look, not the text's, so
    /// they are taken off, and the editor shows them as it shows any link.
    /// </summary>
    public static CharacterFormat WithoutLinkLook(CharacterFormat f) =>
        f.Link != null && f.Underline && string.Equals(f.Foreground, LinkColour, StringComparison.OrdinalIgnoreCase)
            ? f with { Foreground = "", Underline = false }
            : f;

    /// <summary>The link the character at <paramref name="offset"/> is part of; null for none (or a paragraph's end).</summary>
    public static string? LinkOfCharacter(TextDocument document, int offset)
    {
        if (offset < 0 || offset >= document.Length) return null;
        var (index, inner) = document.Locate(offset);
        var pos = 0;
        foreach (var run in document.Paragraphs[index].Runs)
        {
            if (inner < pos + run.Length) return run.Format.Link;
            pos += run.Length;
        }
        return null;
    }

    /// <summary>Where Ctrl+click on the character at an offset goes: its link, or a cross-reference's heading; null for neither.</summary>
    public static string? DestinationOfCharacter(TextDocument document, int offset)
    {
        if (offset < 0 || offset >= document.Length) return null;
        var (index, inner) = document.Locate(offset);
        var pos = 0;
        foreach (var run in document.Paragraphs[index].Runs)
        {
            if (inner < pos + run.Length) return run.CrossRef?.Address ?? run.Format.Link;
            pos += run.Length;
        }
        return null;
    }

    /// <summary>
    /// The whole link at a caret or selection start: the one the character
    /// after it is in, else the one before it. Null when neither is a link.
    /// </summary>
    public static (int Start, int Length, string Address)? At(TextDocument document, int offset)
    {
        var address = LinkOfCharacter(document, offset);
        var from = offset;
        if (address == null)
        {
            address = LinkOfCharacter(document, offset - 1);
            from = offset - 1;
        }
        if (address == null) return null;

        var start = from;
        while (start > 0 && LinkOfCharacter(document, start - 1) == address) start--;
        var end = from + 1;
        while (end < document.Length && LinkOfCharacter(document, end) == address) end++;
        return (start, end - start, address);
    }

    /// <summary>
    /// The format text typed at <paramref name="offset"/> takes, from what it
    /// would inherit: inside a link it is part of it; at either edge it is not.
    /// </summary>
    public static CharacterFormat ForTyping(TextDocument document, int offset, CharacterFormat inherited)
    {
        // A bookmark the same way: typed text joins one only inside it (Phase 63).
        inherited = Bookmarks.ForTyping(document, offset, inherited);
        if (inherited.Link == null) return inherited;
        return LinkOfCharacter(document, offset - 1) == inherited.Link && LinkOfCharacter(document, offset) == inherited.Link
            ? inherited
            : inherited with { Link = null };
    }

    private static readonly Regex Email = new(@"^[\w.+-]+@[\w-]+(\.[\w-]+)+$", RegexOptions.Compiled);
    private static readonly Regex Scheme = new(@"^[a-zA-Z][a-zA-Z0-9+.-]*:", RegexOptions.Compiled);

    /// <summary>
    /// An address as typed, made whole: "www.example.com" gets https://, an
    /// e-mail address gets mailto:, anything with a scheme stays as it is.
    /// </summary>
    public static string Normalize(string address)
    {
        address = address.Trim();
        if (address.Length == 0) return address;
        if (Email.IsMatch(address)) return "mailto:" + address;
        if (address.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) return "https://" + address;
        if (Scheme.IsMatch(address) && !Regex.IsMatch(address, @"^[\w-]+(\.[\w-]+)+:\d")) return address;   // not "host.com:8080"
        return Regex.IsMatch(address, @"^[\w-]+(\.[\w-]+)+([:/?#].*)?$") ? "https://" + address : address;
    }

    /// <summary>
    /// Whether #Writer will follow an address: web pages and e-mail only.
    /// Anything else — a file, a program's own scheme — could run something
    /// on the reader's machine, and a document is not to be trusted with that.
    /// </summary>
    public static bool CanFollow(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeMailto);

    // ---- places in the document ------------------------------------------

    /// <summary>
    /// Whether an address is a place in the document: "#" and a heading's
    /// text ("#Introduction"). It finds the first heading whose text matches,
    /// ignoring case, spaces and punctuation (<see cref="Slug"/>), so it
    /// follows the heading wherever it moves; renaming the heading leaves the
    /// link going nowhere, as a Word link to a deleted bookmark does.
    /// </summary>
    public static bool IsInternal(string address) => address.StartsWith('#');

    /// <summary>The address of a place in the document: its heading.</summary>
    public static string ToHeading(string headingText) => "#" + headingText;

    /// <summary>The heading's text a place's address names: "#Introduction" gives Introduction.</summary>
    public static string HeadingName(string address) => IsInternal(address) ? address[1..] : address;

    /// <summary>
    /// A heading's text as GitHub makes it an anchor: lower case, letters,
    /// digits, hyphens and underscores kept, each space a hyphen, the rest
    /// dropped ("Part 1: The Road" is part-1-the-road).
    /// </summary>
    public static string Slug(string text)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var c in text.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c) || c is '-' or '_') sb.Append(c);
            else if (c == ' ') sb.Append('-');
        }
        return sb.ToString();
    }

    /// <summary>The paragraph a place in the document is: the first heading its name matches; null when none does.</summary>
    public static int? Target(TextDocument document, string address)
    {
        if (!IsInternal(address)) return null;
        var slug = Slug(HeadingName(address));
        foreach (var entry in DocumentOutline.Of(document))
            if (Slug(entry.Text) == slug) return entry.Paragraph;
        return null;
    }

    /// <summary>The headings a link can go to, in order, as their addresses' names.</summary>
    public static IReadOnlyList<string> Places(TextDocument document) =>
        DocumentOutline.Of(document).Select(e => e.Text).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The address a file named a bookmark by, before it is known which heading it is on ("#bm:_Toc12").</summary>
    public static string ToBookmark(string name) => "#bm:" + name;

    /// <summary>
    /// After reading a file: each link to a place made a link to its heading
    /// ("#Introduction"), from a bookmark's name (with the text of the
    /// paragraph it marks) or an anchor's slug ("#the-road"). A link whose
    /// place is not a heading keeps its text and loses the link.
    /// </summary>
    public static void ResolvePlaces(TextDocument document, IReadOnlyDictionary<string, string>? bookmarkTexts = null)
    {
        if (!document.Paragraphs.Any(p => p.Runs.Any(r => r.Format.Link is { } l && IsInternal(l) || r.CrossRef != null))) return;
        var headings = DocumentOutline.Of(document).Select(e => e.Text).ToList();
        string? Resolve(string link)
        {
            var name = HeadingName(link);
            if (name.StartsWith("bm:", StringComparison.Ordinal))
            {
                if (bookmarkTexts == null || !bookmarkTexts.TryGetValue(name[3..], out var text)) return null;
                name = text;
            }
            var slug = Slug(name);
            var heading = headings.FirstOrDefault(h => Slug(h) == slug);
            return heading == null ? null : ToHeading(heading);
        }
        document.MapCharacterFormat(0, document.Length, f => f.Link is { } link && IsInternal(link) ? f with { Link = Resolve(link) } : f);

        // Cross-references likewise: one whose heading is not found keeps the name it was read with, and shows what the file said it did.
        document.MapRuns(r => r.CrossRef is { } reference && Resolve(reference.Address) is { } heading && HeadingName(heading) != reference.Heading
            ? Run.ForCrossRef(reference with { Heading = HeadingName(heading), LastShown = null }, r.Format)
            : r);
    }

    /// <summary>A HYPERLINK field's instruction for an address, as Word writes it in RTF.</summary>
    public static string FieldInstruction(string address) => $"HYPERLINK \"{address.Replace("\"", "%22")}\"";

    private static readonly Regex Field = new(@"^\s*HYPERLINK\s+(?:""([^""]*)""|([^\s\\""]\S*))", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// The address a HYPERLINK field goes to: "HYPERLINK \"https://…\" \o tip"
    /// gives https://…. Null for another field, or one going to a place in
    /// the document only (\l), which #Writer does not keep.
    /// </summary>
    public static string? FieldTarget(string? instruction)
    {
        if (instruction == null) return null;
        var match = Field.Match(instruction);
        if (match.Success)
        {
            var address = (match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value).Trim();
            if (address.Length > 0) return address;
        }
        // A place in the document: \l and its bookmark, resolved once the file is read (ResolvePlaces).
        var place = Regex.Match(instruction, @"^\s*HYPERLINK\b.*?\\l\s+""([^""]+)""", RegexOptions.IgnoreCase);
        return place.Success ? ToBookmark(place.Groups[1].Value) : null;
    }

    /// <summary>A HYPERLINK field to a bookmark, as Word writes one to a place in the document.</summary>
    public static string BookmarkFieldInstruction(string bookmark) => $"HYPERLINK \\l \"{bookmark}\"";

    /// <summary>What an address shows as when a link is made without text: "mailto:" left off.</summary>
    public static string DisplayText(string address) =>
        address.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? address["mailto:".Length..] : address;

    // An address at the end of what was typed: a web address (with a scheme,
    // or starting www.), or an e-mail address. Punctuation after it is not part of it.
    private static readonly Regex TypedAddress = new(
        @"(?<![\w@./:-])((?:https?://|ftp://|www\.)[^\s<>""]+|[\w.+-]+@[\w-]+(?:\.[\w-]+)+)[""'”’]*$", RegexOptions.Compiled);

    /// <summary>
    /// The address that <paramref name="before"/> (the text before the caret,
    /// within the paragraph) ends with: its start in that text, its length,
    /// and the address it links to. Null when it does not end with one.
    /// </summary>
    public static (int Start, int Length, string Address)? TypedAt(string before)
    {
        var match = TypedAddress.Match(before);
        if (!match.Success) return null;
        var text = match.Groups[1].Value.TrimEnd('.', ',', ';', ':', '!', '?', '\'', '"', '’', '”');
        // A closing bracket ends an address unless the address opened one (a Wikipedia page's "(disambiguation)").
        while (text.EndsWith(')') && text.Count(c => c == ')') > text.Count(c => c == '(')) text = text[..^1];
        if (text.Length < 5 || text.EndsWith("://", StringComparison.Ordinal) || text.Equals("www.", StringComparison.OrdinalIgnoreCase)) return null;
        if (text.StartsWith("www.", StringComparison.OrdinalIgnoreCase) && !text[4..].Contains('.')) return null;
        return (match.Groups[1].Index, text.Length, Normalize(text));
    }
}
