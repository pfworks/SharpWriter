using System;
using System.Collections.Generic;
using System.Linq;

namespace SharpWriter.Model;

/// <summary>What a cross-reference shows of the heading it refers to.</summary>
public enum CrossRefKind
{
    /// <summary>The heading's words: "Part 1: The Road".</summary>
    Text,

    /// <summary>The number of the page it is on, as printed.</summary>
    Page,

    /// <summary>"above" or "below", as it stands before or after the reference.</summary>
    AboveBelow,

    /// <summary>The heading's number, as a numbered heading shows it ("2.1"): Word's REF with \r (Phase 46).</summary>
    Number,
}

/// <summary>
/// A cross-reference (Insert ▸ Cross-reference): one character in the text,
/// showing something of a heading — its words, its page, or which way it is —
/// worked out afresh at every layout, as Word's REF and PAGEREF fields are
/// when they update. The heading is named as a link to a place is
/// (<see cref="Hyperlinks.Target"/>), so it follows the heading wherever it moves.
/// </summary>
/// <param name="LastShown">
/// What a file said it showed, when read from one: shown in place of the
/// error for a reference to a place that is no heading (a figure's bookmark, say).
/// </param>
public sealed record CrossRefContent(string Heading, CrossRefKind Kind = CrossRefKind.Text, string? LastShown = null)
{
    /// <summary>Where the reference goes, as a link would: Ctrl+click follows it.</summary>
    public string Address => Hyperlinks.ToHeading(Heading);
}

public static class CrossReferences
{
    /// <summary>What a reference to a heading that is not there shows: Word's words for it.</summary>
    public const string Missing = "Error! Reference source not found.";

    /// <summary>
    /// What a reference in paragraph <paramref name="paragraph"/> shows now:
    /// the heading's words, its page (from <paramref name="pageOf"/>, the
    /// layout's; "?" until there is one), or "above"/"below".
    /// </summary>
    public static string Shown(TextDocument document, int paragraph, CrossRefContent reference, Func<int, string?>? pageOf)
    {
        if (Hyperlinks.Target(document, reference.Address) is not { } heading) return reference.LastShown ?? Missing;
        return reference.Kind switch
        {
            CrossRefKind.Page => pageOf?.Invoke(heading) ?? "?",
            CrossRefKind.AboveBelow => heading < paragraph ? "above" : "below",
            // Its number as its list shows it, the full stop after it left off, as Word's \r gives it; 0 for a heading with none, as Word's.
            CrossRefKind.Number => document.Paragraphs[heading].Format.List == ListKind.Number && document.ListMarkers()[heading] is { Length: > 0 } number
                ? number.TrimEnd('.') : "0",
            _ => DocumentOutline.Display(document.Paragraphs[heading]),
        };
    }

    /// <summary>Every cross-reference in the body, with its paragraph.</summary>
    public static IEnumerable<(int Paragraph, CrossRefContent Reference)> All(TextDocument document)
    {
        for (var i = 0; i < document.Paragraphs.Count; i++)
            foreach (var run in document.Paragraphs[i].Runs)
                if (run.CrossRef is { } reference) yield return (i, reference);
    }

    /// <summary>
    /// The document as plain text, each cross-reference as what it shows (its
    /// page from <paramref name="pageOf"/>), for a .txt file.
    /// </summary>
    public static string PlainText(TextDocument document, Func<CrossRefContent, string?>? pageOf)
    {
        var captions = document.Paragraphs.Any(p => p.Runs.Any(r => r.IsSequence));
        var dates = document.Paragraphs.Any(p => p.Runs.Any(r => r.IsDateField));
        var cites = document.Paragraphs.Any(p => p.Runs.Any(r => r.IsCitation || r.IsBibliography));
        if (!All(document).Any() && !captions && !dates && !cites) return document.GetText();
        var numbers = captions ? Captions.Numbers(document.Paragraphs) : null;
        return string.Join("\n", document.Paragraphs.Select((p, i) =>
        {
            var sb = new System.Text.StringBuilder();
            var at = 0;
            foreach (var r in p.Runs)
            {
                // A caption's number as it shows; a cross-reference as its words.
                sb.Append(r.CrossRef is { } reference ? Shown(document, i, reference, _ => pageOf?.Invoke(reference))
                          : r.Sequence != null ? numbers!.TryGetValue(p, out var own) && own.TryGetValue(at, out var shown) ? shown : "?"
                          : r.DateField is { } date ? DateFields.Shown(date, document.Properties)
                          : r.Citation is { } citation ? Citations.Shown(document, citation)
                          : r.IsBibliography ? string.Join("\n", Citations.Entries(document).Select(Citations.Plain))
                          : r.Text);
                at += r.Length;
            }
            return sb.ToString();
        }));
    }

    /// <summary>Word's field for a reference to a bookmark: REF for the words, PAGEREF for the page, REF \p for above or below.</summary>
    public static string FieldInstruction(CrossRefKind kind, string bookmark) => kind switch
    {
        CrossRefKind.Page => $" PAGEREF {bookmark} \\h ",
        CrossRefKind.AboveBelow => $" REF {bookmark} \\p \\h ",
        CrossRefKind.Number => $" REF {bookmark} \\r \\h ",
        _ => $" REF {bookmark} \\h ",
    };

    /// <summary>
    /// A REF or PAGEREF field read back: the bookmark and what it shows.
    /// Null for any other field, or a REF that asks for something else of
    /// its bookmark (a paragraph number, say), which stays its text.
    /// </summary>
    public static (string Bookmark, CrossRefKind Kind)? FromField(string? instruction)
    {
        if (instruction == null) return null;
        var words = instruction.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2) return null;
        var name = words[1].Trim('"');
        if (name.Length == 0 || name.StartsWith('\\')) return null;
        var switches = words.Skip(2).Select(w => w.ToLowerInvariant()).ToList();
        if (words[0].Equals("PAGEREF", StringComparison.OrdinalIgnoreCase))
            return switches.All(s => s is "\\h" or "\\*" or "mergeformat" or "\\p") ? (name, switches.Contains("\\p") ? CrossRefKind.AboveBelow : CrossRefKind.Page) : null;
        if (!words[0].Equals("REF", StringComparison.OrdinalIgnoreCase)) return null;
        if (switches.Any(s => s is "\\f" or "\\d" or "\\t")) return null;
        // \r, \n and \w are the heading's number, in context or not: its number here.
        if (switches.Any(s => s is "\\n" or "\\r" or "\\w")) return (name, CrossRefKind.Number);
        return (name, switches.Contains("\\p") ? CrossRefKind.AboveBelow : CrossRefKind.Text);
    }

    /// <summary>A short description of a reference, for the status bar and menus: "page of “Part 1: The Road”".</summary>
    public static string Describe(CrossRefContent reference) => reference.Kind switch
    {
        CrossRefKind.Page => $"the page of “{reference.Heading}”",
        CrossRefKind.AboveBelow => $"above or below, for “{reference.Heading}”",
        CrossRefKind.Number => $"the number of “{reference.Heading}”",
        _ => $"the heading “{reference.Heading}”",
    };
}
