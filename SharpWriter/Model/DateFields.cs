using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SharpWriter.Model;

/// <summary>Which date a date field shows (Phase 52): Word's DATE, TIME, CREATEDATE and SAVEDATE.</summary>
public enum DateFieldKind
{
    /// <summary>Today: Word's DATE.</summary>
    Date,
    /// <summary>The time now: Word's TIME (the same clock as DATE; only the default picture differs).</summary>
    Time,
    /// <summary>When the document was made: Word's CREATEDATE.</summary>
    CreateDate,
    /// <summary>When it was last saved: Word's SAVEDATE.</summary>
    SaveDate,
    /// <summary>A table formula (Phase 61.3): Word's = field, its result kept as Word keeps it (<see cref="TableFormulas"/>).</summary>
    Formula,
}

/// <summary>
/// A date field: which date, and Word's date-time picture for it
/// (<c>\@ "dddd, MMMM d, yyyy"</c>); an empty picture is the field's default.
/// What it shows is worked out when it is laid out, as Word updates its date
/// fields when a document is opened or printed.
/// </summary>
public sealed record DateFieldContent(DateFieldKind Kind, string Picture = "", string Formula = "", string Result = "")
{
    /// <summary>Word's field name.</summary>
    public string Name => Kind switch
    {
        DateFieldKind.Time => "TIME",
        DateFieldKind.CreateDate => "CREATEDATE",
        DateFieldKind.SaveDate => "SAVEDATE",
        DateFieldKind.Formula => "=",
        _ => "DATE",
    };

    /// <summary>
    /// Word's field instruction: <c>DATE \@ "M/d/yyyy"</c>, or the name alone
    /// with no picture; a formula's <c>=SUM(ABOVE) \# "0.00"</c>.
    /// </summary>
    public string FieldInstruction => Kind == DateFieldKind.Formula
        ? "=" + Formula + (Picture.Length == 0 ? "" : $" \\# \"{Picture}\"")
        : Picture.Length == 0 ? Name : $"{Name} \\@ \"{Picture}\"";

    /// <summary>The picture in force: its own, or Word's default for the field (a formula's none).</summary>
    public string Effective => Picture.Length > 0 || Kind == DateFieldKind.Formula ? Picture : DateFields.DefaultPicture(Kind);
}

/// <summary>
/// Date fields as Word has them: its date-time pictures, its Insert ▸ Date and
/// Time list, its fields' defaults; every rule here is one Word showed
/// (FEATURES.md, Phase 52).
/// </summary>
public static class DateFields
{
    /// <summary>The clock: now, unless a test or harness holds it still.</summary>
    public static Func<DateTime> Clock { get; set; } = () => DateTime.Now;

    /// <summary>Word's message for a picture with a quote left open, shown as the field's result.</summary>
    public const string UnmatchedQuotes = "Error! Picture string contains unmatched quotes.";

    /// <summary>Insert ▸ Date and Time's list (Word's, for English (United States)), in Word's order.</summary>
    public static readonly IReadOnlyList<string> Formats = new[]
    {
        "M/d/yyyy", "dddd, MMMM d, yyyy", "MMMM d, yyyy", "M/d/yy", "yyyy-MM-dd", "d-MMM-yy", "M.d.yyyy", "MMM. d, yy",
        "d MMMM yyyy", "MMMM yy", "MMM-yy", "M/d/yyyy h:mm am/pm", "M/d/yyyy h:mm:ss am/pm", "h:mm am/pm", "h:mm:ss am/pm",
        "HH:mm", "HH:mm:ss",
    };

    /// <summary>What each field shows with no picture, as Word's: DATE the short date, TIME the short time, the others both.</summary>
    public static string DefaultPicture(DateFieldKind kind) => kind switch
    {
        DateFieldKind.Date => "M/d/yyyy",
        DateFieldKind.Time => "h:mm AM/PM",
        _ => "M/d/yyyy h:mm:ss AM/PM",
    };

    /// <summary>
    /// What a field shows now: today and the time for DATE and TIME; the
    /// document's created and saved times (to the minute, as Word keeps them)
    /// for the others, all noughts before it has been saved, as Word shows them.
    /// </summary>
    public static string Shown(DateFieldContent field, DocumentProperties? properties)
    {
        // A formula shows the result it keeps, worked out when it was put in or last updated (TableFormulas).
        if (field.Kind == DateFieldKind.Formula) return field.Result;
        DateTime? when = field.Kind switch
        {
            DateFieldKind.CreateDate => properties?.Created,
            DateFieldKind.SaveDate => properties?.Modified,
            _ => Clock(),
        };
        if (when is { } w && field.Kind is DateFieldKind.CreateDate or DateFieldKind.SaveDate)
            when = new DateTime(w.Year, w.Month, w.Day, w.Hour, w.Minute, 0, w.Kind);
        return Format(when, field.Effective);
    }

    /// <summary>
    /// A date in a Word date-time picture. M MM MMM MMMM the month; d dd ddd
    /// dddd the day (D the same); y or yy, yyyy the year; h hh and H HH the
    /// hour, 12 or 24; m mm the minutes; s ss the seconds; am/pm (either case)
    /// AM or PM; 'text' as it is; anything else as it is. Null is no date:
    /// noughts, as Word shows a document never saved.
    /// </summary>
    public static string Format(DateTime? date, string picture)
    {
        var english = CultureInfo.GetCultureInfo("en-US").DateTimeFormat;
        var text = new StringBuilder();
        for (var i = 0; i < picture.Length;)
        {
            var c = picture[i];
            if (c == '\'')
            {
                var close = picture.IndexOf('\'', i + 1);
                if (close < 0) return UnmatchedQuotes;
                text.Append(picture, i + 1, close - i - 1);
                i = close + 1;
                continue;
            }
            if (string.Compare(picture, i, "am/pm", 0, 5, StringComparison.OrdinalIgnoreCase) == 0)
            {
                text.Append(date is { Hour: >= 12 } ? "PM" : "AM");
                i += 5;
                continue;
            }

            // A run of one letter: M and m, H and h told apart, the rest either case.
            var letter = c is 'M' or 'm' or 'H' or 'h' ? c : char.ToLowerInvariant(c);
            if (letter is not ('M' or 'm' or 'H' or 'h' or 'd' or 'y' or 's'))
            {
                text.Append(c);
                i++;
                continue;
            }
            var count = 0;
            while (i < picture.Length && (letter is 'M' or 'm' or 'H' or 'h' ? picture[i] == letter : char.ToLowerInvariant(picture[i]) == letter))
            {
                count++;
                i++;
            }
            text.Append(Part(date, letter, count, english));
        }
        return text.ToString();
    }

    private static string Part(DateTime? date, char letter, int count, DateTimeFormatInfo english)
    {
        string Number(int value, int width) => value.ToString(new string('0', Math.Max(1, width)), CultureInfo.InvariantCulture);
        if (date is not { } d)
            return letter switch
            {
                'y' => count >= 3 ? "0000" : "00",
                'M' or 'd' when count >= 3 => "",
                _ => count >= 2 ? "00" : "0",
            };
        return letter switch
        {
            'M' => count switch { 1 => Number(d.Month, 1), 2 => Number(d.Month, 2), 3 => english.GetAbbreviatedMonthName(d.Month), _ => english.GetMonthName(d.Month) },
            'd' => count switch { 1 => Number(d.Day, 1), 2 => Number(d.Day, 2), 3 => english.GetAbbreviatedDayName(d.DayOfWeek), _ => english.GetDayName(d.DayOfWeek) },
            'y' => count >= 3 ? Number(d.Year, 4) : Number(d.Year % 100, 2),
            'h' => Number(d.Hour % 12 == 0 ? 12 : d.Hour % 12, Math.Min(count, 2)),
            'H' => Number(d.Hour, Math.Min(count, 2)),
            'm' => Number(d.Minute, Math.Min(count, 2)),
            _ => Number(d.Second, Math.Min(count, 2)),
        };
    }

    /// <summary>
    /// A date field from a Word field instruction (<c>DATE \@ "M/d/yyyy" \* MERGEFORMAT</c>),
    /// or null when it is not one. Its other switches are let go.
    /// </summary>
    public static DateFieldContent? FromField(string? instruction)
    {
        if (instruction == null) return null;
        var trimmed = instruction.Trim();
        // A formula: = and its expression, up to its switches; its number picture after \#.
        if (trimmed.StartsWith('='))
        {
            var cut = trimmed.IndexOf('\\');
            var expression = (cut < 0 ? trimmed[1..] : trimmed[1..cut]).Trim();
            var numbers = "";
            var hash = trimmed.IndexOf("\\#", StringComparison.Ordinal);
            if (hash >= 0)
            {
                var rest = trimmed[(hash + 2)..].TrimStart();
                if (rest.StartsWith('"')) { var close = rest.IndexOf('"', 1); numbers = close > 0 ? rest[1..close] : rest[1..]; }
                else { var end = rest.IndexOfAny(new[] { ' ', '\t' }); numbers = end < 0 ? rest : rest[..end]; }
            }
            return new DateFieldContent(DateFieldKind.Formula, numbers, expression);
        }
        var space = trimmed.IndexOfAny(new[] { ' ', '\t' });
        var name = (space < 0 ? trimmed : trimmed[..space]).ToUpperInvariant();
        DateFieldKind? kind = name switch
        {
            "DATE" => DateFieldKind.Date,
            "TIME" => DateFieldKind.Time,
            "CREATEDATE" => DateFieldKind.CreateDate,
            "SAVEDATE" => DateFieldKind.SaveDate,
            _ => null,
        };
        if (kind == null) return null;
        var picture = "";
        var at = trimmed.IndexOf("\\@", StringComparison.Ordinal);
        if (at >= 0)
        {
            var rest = trimmed[(at + 2)..].TrimStart();
            if (rest.StartsWith('"'))
            {
                var close = rest.IndexOf('"', 1);
                picture = close > 0 ? rest[1..close] : rest[1..];
            }
            else
            {
                var end = rest.IndexOfAny(new[] { ' ', '\t' });
                picture = end < 0 ? rest : rest[..end];
            }
        }
        return new DateFieldContent(kind.Value, picture);
    }
}
