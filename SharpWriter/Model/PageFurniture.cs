using System;
using System.Globalization;
using System.Text;

namespace SharpWriter.Model;

/// <summary>
/// A page header or footer: three slots that sit left, centre and right in the
/// margin.
///
/// Three slots rather than a full paragraph list, because that is what headers
/// are actually used for — a title on one side and a page number on the other —
/// and it keeps them out of the main flow, where they would otherwise have to
/// be excluded from Find, word counting and the caret.
///
/// Field placeholders such as <c>{page}</c> are expanded at render time; see
/// <see cref="PageFields"/>.
/// </summary>
public sealed record PageFurniture
{
    public static readonly PageFurniture Empty = new();

    public string Left { get; init; } = "";
    public string Center { get; init; } = "";
    public string Right { get; init; } = "";

    public CharacterFormat Format { get; init; } =
        CharacterFormat.Default with { FontSize = 9, Foreground = "#555555" };

    /// <summary>A title page usually wants neither.</summary>
    public bool ShowOnFirstPage { get; init; } = true;

    public bool IsEmpty =>
        Left.Length == 0 && Center.Length == 0 && Right.Length == 0;

    /// <summary>Whether anything should be drawn on a given 1-based page.</summary>
    public bool AppearsOn(int page) => !IsEmpty && (ShowOnFirstPage || page > 1);
}

/// <summary>Everything a field placeholder might need to expand.</summary>
public sealed record PageFieldContext(
    int Page,
    int PageCount,
    string DocumentName,
    DateTime Now)
{
    /// <summary>The page number as its section writes it (i, ii; A, B); the figure when unset.</summary>
    public string? PageText { get; init; }
}

/// <summary>
/// Expands field placeholders in header and footer text.
///
/// Placeholders are braces rather than a rich field object: they survive being
/// typed into a plain text box, round-trip through the file as text, and map
/// straight onto the field codes that DOCX and RTF already use.
/// </summary>
public static class PageFields
{
    public const string Page = "{page}";
    public const string PageCount = "{pages}";
    public const string Date = "{date}";
    public const string Time = "{time}";
    public const string DocumentName = "{name}";

    /// <summary>The fields offered in the UI, with a label for each.</summary>
    public static readonly (string Token, string Label)[] All =
    {
        (Page, "Page number"),
        (PageCount, "Total pages"),
        (Date, "Date"),
        (Time, "Time"),
        (DocumentName, "Document name"),
    };

    /// <summary>
    /// Replaces every placeholder. Unknown braces are left alone, so text that
    /// merely happens to contain braces is not mangled.
    /// </summary>
    public static string Expand(string template, PageFieldContext context)
    {
        if (string.IsNullOrEmpty(template) || template.IndexOf('{') < 0) return template;

        var culture = CultureInfo.CurrentCulture;
        var result = new StringBuilder(template.Length + 8);

        var index = 0;
        while (index < template.Length)
        {
            var open = template.IndexOf('{', index);
            if (open < 0) { result.Append(template, index, template.Length - index); break; }

            var close = template.IndexOf('}', open);
            if (close < 0) { result.Append(template, index, template.Length - index); break; }

            result.Append(template, index, open - index);

            var token = template.Substring(open, close - open + 1);
            result.Append(token.ToLowerInvariant() switch
            {
                Page => context.PageText ?? context.Page.ToString(culture),
                PageCount => context.PageCount.ToString(culture),
                Date => context.Now.ToString("d", culture),
                Time => context.Now.ToString("t", culture),
                DocumentName => context.DocumentName,
                _ => token,                      // not a field; leave it be
            });

            index = close + 1;
        }

        return result.ToString();
    }

    /// <summary>True when the text uses a field that depends on the page.</summary>
    public static bool VariesByPage(string template) =>
        template.Contains(Page, StringComparison.OrdinalIgnoreCase) ||
        template.Contains(PageCount, StringComparison.OrdinalIgnoreCase);
}
