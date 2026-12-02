namespace SharpWriter.Model;

/// <summary>
/// A mathematical expression embedded in a run, kept as its LaTeX source.
///
/// Like a picture it occupies one object-replacement character, so offsets,
/// selection, undo and Find need nothing special. The source is the equation:
/// how it looks is worked out from it, at the run's size and colour, whenever
/// it is drawn or exported, so it always matches the text around it.
/// </summary>
public sealed record EquationContent
{
    /// <summary>The expression in LaTeX's math mode, without delimiters: <c>\frac{a}{b}</c>, not <c>$\frac{a}{b}$</c>.</summary>
    public string Latex { get; init; } = "";

    /// <summary>
    /// Display style, as LaTeX's <c>\[ … \]</c>: limits above and below, full-size
    /// fractions, and its own centred line when it is alone in its paragraph.
    /// Inline style otherwise, as <c>$ … $</c>, kept compact to sit in running text.
    /// </summary>
    public bool Display { get; init; }

    /// <summary>The source with any delimiters a user pasted taken off: $…$, $$…$$, \(…\), \[…\].</summary>
    public static string StripDelimiters(string latex)
    {
        var s = (latex ?? "").Trim();
        foreach (var (open, close) in new[] { ("$$", "$$"), ("\\[", "\\]"), ("\\(", "\\)"), ("$", "$") })
        {
            if (s.Length >= open.Length + close.Length && s.StartsWith(open) && s.EndsWith(close))
                return s[open.Length..^close.Length].Trim();
        }
        return s;
    }
}
