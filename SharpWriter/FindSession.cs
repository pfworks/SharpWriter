using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using SharpWriter.Model;

namespace SharpWriter;

/// <summary>A span of the document and what to put in its place.</summary>
/// <summary>
/// A span of the document and what to put in its place: its text, given a
/// format besides when Replace with has one (Phase 62.2); or, keeping its
/// text, only the format (Word's Replace with formatting and nothing typed).
/// </summary>
public readonly record struct TextReplacement(int Start, int Length, string Text, SharpWriter.Model.FindFormat? Format = null, bool KeepText = false);

/// <summary>What a search works on: the document's text, its selection, and the edits it may make.</summary>
public interface IFindTarget
{
    string DocumentText { get; }

    /// <summary>
    /// The text searched (Phase 62): the document's, with each object
    /// character told apart as Word's ^f, ^e and ^g find them — a footnote's
    /// mark <see cref="SearchQuery.FootnoteMark"/>, an endnote's, a picture's —
    /// at the same places, so a match's offsets are the document's.
    /// </summary>
    string SearchText => DocumentText;

    (int Start, int Length) Selection { get; }
    int CaretIndex { get; }
    void SelectRange(int start, int length);
    void ReplaceRange(int start, int length, string replacement);

    /// <summary>Replaces each span, in order and not overlapping, as one undoable edit that keeps the formatting at each.</summary>
    void ReplaceSpans(IReadOnlyList<TextReplacement> replacements);

    /// <summary>The stretches of text with a formatting (Phase 62.2), for Find's Format; none where the target cannot say.</summary>
    IReadOnlyList<(int Start, int Length)> FormatSpans(FindFormat format) => Array.Empty<(int, int)>();

    /// <summary>The document's footnotes and endnotes (Phase 62.3), by where their marks stand; none where it has none.</summary>
    IReadOnlyList<(int Offset, NoteContent Note)> Notes => Array.Empty<(int, NoteContent)>();

    /// <summary>
    /// The paragraphs the notes are numbered through, so a note can be named
    /// as its mark shows it ("footnote 2"); none where the target cannot say.
    /// </summary>
    IReadOnlyList<Paragraph> Paragraphs => Array.Empty<Paragraph>();

    /// <summary>
    /// Replace All in the body and the notes as one undoable edit: each
    /// span, and each note given what <paramref name="notes"/> makes of it (null to leave it).
    /// </summary>
    void ReplaceSpans(IReadOnlyList<TextReplacement> replacements, Func<NoteContent, NoteContent?> notes) => ReplaceSpans(replacements);
}

/// <summary>
/// One search: the term, the replacement and the options, and what Find Next,
/// Find Previous, Replace and Replace All do with them.
///
/// Moved out of the Find and Replace window so the graphical dialog, the
/// text-mode dialog and F3 on its own all search the same way, and so the
/// behaviour is testable without a window. Each operation returns the message
/// the dialog shows — "Match 3 of 12.", "Cannot find “x”." — rather than
/// showing it itself.
/// </summary>
public sealed class FindSession
{
    private readonly IFindTarget _target;

    public FindSession(IFindTarget target) => _target = target;

    public string Term { get; set; } = "";
    public string Replacement { get; set; } = "";
    public bool MatchCase { get; set; }
    public bool WholeWord { get; set; }
    public bool WrapAround { get; set; } = true;

    /// <summary>The term is a .NET regular expression, and the replacement may use what it captures.</summary>
    public bool UseRegex { get; set; }

    /// <summary>Word's Use wildcards (Phase 62): ?, *, [a-z], {n,m}, @, &lt; &gt; and groups, \1 in the replacement.</summary>
    public bool Wildcards { get; set; }

    /// <summary>Word's Match prefix and Match suffix: the term at a word's start, or at its end.</summary>
    public bool MatchPrefix { get; set; }
    public bool MatchSuffix { get; set; }

    /// <summary>
    /// The selection as a search term, the way Word and most editors seed Find
    /// — but only a single-line selection, which is almost always what was meant.
    /// With regular expressions on, it is escaped, so it still finds itself.
    /// </summary>
    public string? SeedFromSelection()
    {
        var (start, length) = _target.Selection;
        if (length <= 0 || length > 200) return null;

        var selected = _target.DocumentText.Substring(start, length);
        if (selected.IndexOf('\n') >= 0 || selected.IndexOf('\r') >= 0) return null;

        Term = UseRegex ? Regex.Escape(selected) : selected;
        return Term;
    }

    /// <summary>The formatting Find asks for (Phase 62.2); null for any.</summary>
    public FindFormat? FindFormat { get; set; }

    /// <summary>The formatting Replace gives; null to leave the formatting as it is.</summary>
    public FindFormat? ReplaceFormat { get; set; }

    private bool Formatted => FindFormat is { IsEmpty: false };

    /// <summary>Footnotes and endnotes searched too (Phase 62.3), as Word's Replace All goes through every story. On by default.</summary>
    public bool IncludeNotes { get; set; } = true;

    /// <summary>The matches in a note's text, as in the body's.</summary>
    private List<SearchMatch> NoteMatches(SearchQuery? query, NoteContent note)
    {
        var text = note.Text;
        if (!Formatted) return query!.All(text);
        var spans = FormatSearch.Spans(new TextDocument(note.Paragraphs), FindFormat!);
        if (query == null) return spans.Select(s => new SearchMatch(s.Start, s.Length)).ToList();
        return query.All(text).Where(m => spans.Any(s => m.Index >= s.Start && m.Index + m.Length <= s.Start + s.Length)).ToList();
    }

    /// <summary>Each note with a match, by its mark's place, and how many it has.</summary>
    private List<(int Offset, NoteContent Note, int Count)> NotesWithMatches(SearchQuery? query) =>
        !IncludeNotes ? new() : _target.Notes.Select(n => (n.Offset, n.Note, NoteMatches(query, n.Note).Count)).Where(n => n.Count > 0).ToList();

    /// <summary>
    /// Find Next going into a note, Word's next story: the note's mark
    /// selected, and the note named with its match's words around it.
    /// </summary>
    private string ShowNote((int Offset, NoteContent Note, int Count) found, SearchQuery? query, string suffix)
    {
        _target.SelectRange(found.Offset, 1);
        var match = NoteMatches(query, found.Note)[0];
        var text = found.Note.Text.Replace('\n', ' ');
        var from = Math.Max(0, match.Index - 20);
        var shown = text.Substring(from, Math.Min(text.Length - from, match.Length + 40)).Trim();
        var name = NoteSearch.Name(_target.Paragraphs, found.Note).Trim();
        return $"In {name}{(found.Count > 1 ? $" ({found.Count} matches)" : "")}: “{(from > 0 ? "…" : "")}{shown}{(from + match.Length + 40 < text.Length ? "…" : "")}”{suffix}.";
    }

    /// <summary>
    /// The search as it stands, or why there is none: a query for the term,
    /// or none at all when only formatting is asked for (each stretch with it
    /// is then a match, as Word finds formatting alone).
    /// </summary>
    private bool Ready(out SearchQuery? query, out string error)
    {
        query = null;
        error = "";
        if (Term.Length == 0 && Formatted) return true;
        var (made, problem) = SearchQuery.Create(Term, new SearchOptions(MatchCase, WholeWord, UseRegex, Wildcards, MatchPrefix, MatchSuffix));
        query = made;
        error = problem ?? "";
        return made != null;
    }

    /// <summary>Every match, left to right: the term's, those of them in the formatting asked for, or the formatting's own stretches.</summary>
    private List<SearchMatch> Matches(SearchQuery? query, string text)
    {
        if (!Formatted) return query!.All(text);
        var spans = _target.FormatSpans(FindFormat!);
        if (query == null) return spans.Select(s => new SearchMatch(s.Start, s.Length)).ToList();
        return query.All(text).Where(m => spans.Any(s => m.Index >= s.Start && m.Index + m.Length <= s.Start + s.Length)).ToList();
    }

    /// <summary>Runs a search, turning a pattern that runs too long into a message instead of a hang.</summary>
    private static string Guarded(Func<string> search)
    {
        try { return search(); }
        catch (RegexMatchTimeoutException)
        {
            return "The pattern took too long to search with. Try a simpler one.";
        }
    }

    public string FindNext() => Guarded(() =>
    {
        if (!Ready(out var query, out var error)) return error;

        var text = _target.SearchText;
        var (start, length) = _target.Selection;

        // Start past the current match so Find Next advances rather than
        // re-finding what is already selected.
        var from = length > 0 ? start + 1 : _target.CaretIndex;

        var all = Matches(query, text);
        var notes = NotesWithMatches(query);

        // The nearer of the body's next match and the next note with one (Phase 62.3), then from the top.
        SearchMatch? body = all.FirstOrDefault(m => m.Index >= from) is { Length: > 0 } b ? b : null;
        var note = notes.FirstOrDefault(n => n.Offset >= from);
        var wrapped = false;
        if (body == null && note.Note == null && WrapAround)
        {
            body = all.Count > 0 ? all[0] : null;
            note = notes.FirstOrDefault();
            wrapped = true;
        }
        if (note.Note != null && (body == null || note.Offset < body.Value.Index))
            return ShowNote(note, query, wrapped ? " (wrapped to top)" : "");
        if (body is not { } match) return NotFound();

        _target.SelectRange(match.Index, match.Length);
        return Report(all, match.Index, wrapped || match.Index < from ? " (wrapped to top)" : "");
    });

    public string FindPrevious() => Guarded(() =>
    {
        if (!Ready(out var query, out var error)) return error;

        var text = _target.SearchText;
        var (start, length) = _target.Selection;
        var from = length > 0 ? start : _target.CaretIndex;

        var all = Matches(query, text);
        SearchMatch? found = null;
        for (var i = all.Count - 1; i >= 0 && found == null; i--)
            if (all[i].Index < from) found = all[i];
        if (found == null && WrapAround && all.Count > 0) found = all[^1];
        if (found is not { } match) return NotFound();

        _target.SelectRange(match.Index, match.Length);
        return Report(all, match.Index, match.Index > from ? " (wrapped to bottom)" : "");
    });

    private SearchMatch? Next(List<SearchMatch> all, int from)
    {
        foreach (var m in all)
            if (m.Index >= from) return m;
        return WrapAround && all.Count > 0 ? all[0] : null;
    }

    /// <summary>What a match becomes: its replacement text with Replace's formatting, or, with formatting and nothing typed, its own text in that formatting.</summary>
    private TextReplacement ReplacementFor(SearchQuery? query, SearchMatch match, string source)
    {
        var found = source.Substring(match.Index, match.Length);
        var given = ReplaceFormat is { IsEmpty: false } format ? format : null;
        if (given != null && Replacement.Length == 0) return new TextReplacement(match.Index, match.Length, found, given, KeepText: true);
        var text = query == null ? WordSearch.Replacement(Replacement, found, null) : query.Expand(match, Replacement, found);
        // Word gives the replacement the found text's capitals, with Match case off and no pattern.
        if (!MatchCase && !Wildcards && !UseRegex) text = WordSearch.MatchCaseOf(found, text);
        return new TextReplacement(match.Index, match.Length, text, given);
    }

    /// <summary>
    /// Replaces the selection when it is itself a match, then advances. When it
    /// isn't, this just finds the next match — so Replace pressed twice does
    /// "find, then replace" rather than silently skipping an occurrence.
    /// </summary>
    public string ReplaceOne() => Guarded(() =>
    {
        if (!Ready(out var query, out var error)) return error;

        var text = _target.SearchText;
        var (start, length) = _target.Selection;

        if (length <= 0 || Matches(query, text).FirstOrDefault(m => m.Index == start && m.Length == length) is not { Length: > 0 } match) return FindNext();

        var replacement = ReplacementFor(query, match, _target.DocumentText);
        if (replacement.Format == null) _target.ReplaceRange(start, length, replacement.Text);
        else _target.ReplaceSpans(new[] { replacement });

        // Search resumes after the replacement text.
        var resumeFrom = start + replacement.Text.Length;
        var after = Matches(query, _target.SearchText);
        if (Next(after, resumeFrom) is not { } next) return Count("Replaced 1 occurrence — ");

        _target.SelectRange(next.Index, next.Length);
        return Report(after, next.Index, "", "Replaced 1 occurrence — ");
    });

    public string ReplaceAll() => Guarded(() =>
    {
        if (!Ready(out var query, out var error)) return error;

        // The target does the replacing so each occurrence keeps the formatting
        // around it, and the whole sweep lands as a single undo entry.
        var matches = Matches(query, _target.SearchText);
        var inNotes = NotesWithMatches(query).Sum(n => n.Count);
        if (matches.Count == 0 && inNotes == 0) return NotFound();

        var source = _target.DocumentText;
        var replacements = matches.Select(m => ReplacementFor(query, m, source)).ToList();
        if (inNotes == 0) _target.ReplaceSpans(replacements);
        else
            _target.ReplaceSpans(replacements, note =>
            {
                var found = NoteMatches(query, note);
                return found.Count == 0 ? null : NoteSearch.Apply(note, found.Select(m => ReplacementFor(query, m, note.Text)).ToList());
            });
        var total = matches.Count + inNotes;
        return $"Replaced {total} occurrence{(total == 1 ? "" : "s")}{(inNotes > 0 ? $" ({inNotes} in notes)" : "")}.";
    });

    /// <summary>
    /// How many matches there are, as the dialog shows it while the term is
    /// typed — or, for a pattern still being written, what is wrong with it.
    /// </summary>
    public string Count(string prefix = "")
    {
        if (Term.Length == 0 && !Formatted) return "";
        return Guarded(() =>
        {
            if (!Ready(out var query, out var error)) return error;

            var inNotes = NotesWithMatches(query).Sum(n => n.Count);
            var total = Matches(query, _target.SearchText).Count + inNotes;
            return total == 0
                ? $"{prefix}No matches."
                : $"{prefix}{total} match{(total == 1 ? "" : "es")}{(inNotes > 0 ? $" ({inNotes} in notes)" : "")}.";
        });
    }

    private string NotFound() =>
        Term.Length == 0 && Formatted
            ? $"Cannot find text with this formatting{(WrapAround ? "" : " (wrap-around is off)")}."
            : $"Cannot find “{Term}”{(WrapAround ? "" : " (wrap-around is off)")}.";

    private static string Report(List<SearchMatch> all, int idx, string suffix, string prefix = "")
    {
        var ordinal = all.FindIndex(m => m.Index == idx) + 1;
        return $"{prefix}Match {ordinal} of {all.Count}{suffix}.";
    }
}
