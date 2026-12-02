using System.Collections.Generic;
using System.Linq;

namespace SharpWriter.Model;

/// <summary>
/// The symbols last inserted, newest first, for Insert ▸ Symbol and the
/// dialog's row. Before any is used it holds the ones Word starts with.
/// </summary>
public static class RecentSymbols
{
    public const int Most = 20;

    public static readonly IReadOnlyList<string> Defaults = new[]
    {
        "€", "£", "¥", "©", "®", "™", "±", "≠", "≤", "≥", "÷", "×", "∞", "µ", "α", "β", "π", "Ω", "∑", "☺",
    };

    /// <summary>
    /// The list after a symbol is used: it goes first, once, and the oldest
    /// falls off. A private-use character is left out: it is a picture only in
    /// the font it came from (Wingdings' smiley is U+F04A), and the list keeps no fonts.
    /// </summary>
    public static List<string> Use(IEnumerable<string> recent, string symbol) =>
        UnicodeCatalog.SingleCodePoint(symbol) is >= 0xE000 and <= 0xF8FF
            ? recent.ToList()
            : new[] { symbol }.Concat(recent.Where(s => s != symbol)).Take(Most).ToList();
}
